using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Quaxly.McpBridge.Match.Actions;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.Selection;
using Quaxly.McpBridge.Match.State;
using RainierClientSDK;

namespace Quaxly.McpBridge.Diagnostics;

internal static class DebugSnapshot
{
    private const int VK_F9 = 0x78;
    private const int MaxHistory = 50;

    private static readonly object Sync = new();
    private static readonly List<DebugSnapshotPayload> History = new();
    private static readonly JsonSerializerSettings CompactSettings = new()
    {
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Ignore
    };

    private static volatile bool _watcherStarted;
    private static long _lastTriggerTicks;
    private static int _hotkeyMarkCount;

    public static int HotkeyMarkCount => Volatile.Read(ref _hotkeyMarkCount);

    internal static string ResolveLogFilePath(string? envDebugDir, string userProfileDir)
    {
        var dir = !string.IsNullOrWhiteSpace(envDebugDir)
            ? envDebugDir.Trim()
            : Path.Combine(userProfileDir, ".ptcg-mcp", "debug");
        return Path.Combine(dir, "bridge-snapshots.jsonl");
    }

    public static string LogFilePath => ResolveLogFilePath(
        Environment.GetEnvironmentVariable("PTCG_MCP_DEBUG_DIR"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public static void StartHotkeyWatcher()
    {
        if (_watcherStarted) return;
        _watcherStarted = true;

        var thread = new Thread(HotkeyLoop)
        {
            IsBackground = true,
            Name = "Quaxly.McpBridge.DebugHotkey"
        };
        thread.Start();
        Metadata.Log.Info($"Debug hotkey watcher started (press F9 to capture snapshot -> {LogFilePath}).");
    }

    private static void HotkeyLoop()
    {
        bool wasPressed = false;
        while (true)
        {
            try
            {
                bool isPressed = (GetAsyncKeyState(VK_F9) & 0x8000) != 0;
                if (isPressed && !wasPressed)
                {
                    long nowTicks = DateTime.UtcNow.Ticks;
                    if (nowTicks - Interlocked.Read(ref _lastTriggerTicks) >= TimeSpan.FromMilliseconds(800).Ticks)
                    {
                        Interlocked.Exchange(ref _lastTriggerTicks, nowTicks);
                        TriggerFromHotkey();
                    }
                }
                wasPressed = isPressed;
            }
            catch
            {
                // ignore hotkey polling errors
            }
            Thread.Sleep(50);
        }
    }

    private static void TriggerFromHotkey()
    {
        if (UnityMainThreadDispatcher.Exists())
        {
            UnityMainThreadDispatcher.Instance().Enqueue(() =>
            {
                try
                {
                    CaptureSnapshot("hotkey_F9", saveToHistory: true);
                }
                catch (Exception ex)
                {
                    Metadata.Log.Error($"[DebugSnapshot:hotkey_F9] failed: {ex.Message}");
                }
            });
        }
        else
        {
            try
            {
                CaptureSnapshot("hotkey_F9", saveToHistory: true);
            }
            catch (Exception ex)
            {
                Metadata.Log.Error($"[DebugSnapshot:hotkey_F9] failed: {ex.Message}");
            }
        }
    }

    public static DebugSnapshotPayload CaptureSnapshot(string source, bool saveToHistory)
    {
        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        bool inMatch = mm is not null && match is not null && board is not null;
        string sceneName = ClientContext.GetActiveSceneName();
        bool inLobby = !inMatch && ClientContext.IsLobbyReady();
        bool inMatchQueue = ClientContext.SafeGetInMatchQueue();

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        bool hasSelection = activeSelection is not null || SelectionTracker.IsMulliganOpen;
        string? selectionId = activeSelection?.selectionID ?? (SelectionTracker.IsMulliganOpen ? "mulligan-confirm" : null);
        string? selectionKind = activeSelection?.variableSelection?.GetType().Name
            ?? (SelectionTracker.IsMulliganOpen ? "MulliganConfirm" : null);

        var flags = inMatch && mm is not null && match is not null && board is not null
            ? new DebugFlagsPayload
            {
                isMyTurn = mm.IsMyTurn,
                isSetupPhase = mm.IsSetupPhase,
                canPerformNewActions = mm.CanPerformNewActions,
                isOperationProcessing = mm.IsOperationProcessing,
                canEndTurn = match.canEndTurn,
                endTurnPressed = GameReflect.IsEndTurnPressed(mm),
                showingSetupBanner = GameReflect.IsShowingSetupBanner(mm),
                waitingForReady = GameReflect.IsWaitingForReady(mm),
                gameOver = match.gameOver || board.isGameOver,
                turnNumber = BattleLogTracker.CurrentTurn,
                latestEventSeq = BattleLogTracker.LatestSeq,
                hasSelection = hasSelection,
                selectionId = selectionId,
                selectionKind = selectionKind,
                isMulliganOpen = SelectionTracker.IsMulliganOpen,
                mulliganMode = SelectionTracker.IsMulliganOpen ? SelectionTracker.ActiveMulliganMode : null
            }
            : null;

        int recentSince = Math.Max(0, BattleLogTracker.LatestSeq - 10);
        var snapshot = new DebugSnapshotPayload
        {
            ok = true,
            timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
            source = source,
            sceneName = sceneName,
            inLobby = inLobby,
            inMatch = inMatch,
            inMatchQueue = inMatchQueue,
            matchId = match?.matchID,
            flags = flags,
            actions = inMatch ? ActionExecutor.GetActionsPayload() : null,
            state = inMatch ? BoardSerializer.BuildStatePayload(null, false) : null,
            recentEvents = inMatch ? BattleLogTracker.GetCompactEventsSince(recentSince, true) : null
        };

        if (saveToHistory)
        {
            Interlocked.Increment(ref _hotkeyMarkCount);
            lock (Sync)
            {
                History.Add(snapshot);
                if (History.Count > MaxHistory)
                {
                    History.RemoveAt(0);
                }
            }
            AppendSnapshotToFile(snapshot);
            Metadata.Log.Info($"[DebugSnapshot:{source}] scene={sceneName} inMatch={inMatch} T{BattleLogTracker.CurrentTurn} -> {LogFilePath}");
        }

        return snapshot;
    }

    public static DebugMarksPayload GetMarksPayload(int limit = 20)
    {
        int safeLimit = Math.Clamp(limit, 1, MaxHistory);
        lock (Sync)
        {
            int skip = Math.Max(0, History.Count - safeLimit);
            var marks = History.Skip(skip).ToList();
            return new DebugMarksPayload
            {
                ok = true,
                logFile = LogFilePath,
                count = marks.Count,
                marks = marks
            };
        }
    }

    private static void AppendSnapshotToFile(object snapshot)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var line = JsonConvert.SerializeObject(snapshot, CompactSettings);
            File.AppendAllText(LogFilePath, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Metadata.Log.Error($"[DebugSnapshot] Failed writing {LogFilePath}: {ex.Message}");
        }
    }
}
