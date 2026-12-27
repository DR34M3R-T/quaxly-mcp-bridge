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
    private static readonly List<object> History = new();
    private static readonly JsonSerializerSettings CompactSettings = new()
    {
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Ignore
    };

    private static volatile bool _watcherStarted;
    private static long _lastTriggerTicks;
    private static int _hotkeyMarkCount;

    public static int HotkeyMarkCount => Volatile.Read(ref _hotkeyMarkCount);

    public static string LogFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Quaxly.McpBridge",
        "debug-snapshots.jsonl");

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

    public static object CaptureSnapshot(string source, bool saveToHistory)
    {
        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        bool inMatch = mm is not null && match is not null && board is not null;
        string sceneName = ClientContext.GetActiveSceneName();
        bool inLobby = !inMatch && ClientContext.IsLobbyReady();

        bool inMatchQueue = false;
        try { inMatchQueue = NetworkMatchController.inMatchQueue; } catch { }

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        bool hasSelection = activeSelection is not null || SelectionTracker.IsMulliganOpen;
        string? selectionId = activeSelection?.selectionID ?? (SelectionTracker.IsMulliganOpen ? "mulligan-confirm" : null);
        string? selectionKind = activeSelection?.variableSelection?.GetType().Name
            ?? (SelectionTracker.IsMulliganOpen ? "MulliganConfirm" : null);

        var flags = inMatch && mm is not null && match is not null && board is not null
            ? new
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
                hasSelection,
                selectionId,
                selectionKind,
                isMulliganOpen = SelectionTracker.IsMulliganOpen,
                mulliganMode = SelectionTracker.IsMulliganOpen ? SelectionTracker.ActiveMulliganMode : null
            }
            : null;

        int recentSince = Math.Max(0, BattleLogTracker.LatestSeq - 10);
        var snapshot = new
        {
            ok = true,
            timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
            source,
            sceneName,
            inLobby,
            inMatch,
            inMatchQueue,
            matchId = match?.matchID,
            flags,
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

    public static object GetMarksPayload(int limit = 20)
    {
        int safeLimit = Math.Clamp(limit, 1, MaxHistory);
        lock (Sync)
        {
            int skip = Math.Max(0, History.Count - safeLimit);
            var marks = History.Skip(skip).ToList();
            return new
            {
                ok = true,
                logFile = LogFilePath,
                count = marks.Count,
                marks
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
