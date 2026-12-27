using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using Quaxly.McpBridge.Match.Lifecycle;
using _Rainier.Scripts.BattleLog;

namespace Quaxly.McpBridge.Match.State;

internal static class BattleLogTracker
{
    private sealed class ReferenceComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceComparer Instance = new();
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    internal sealed class BattleLogEventRecord
    {
        public int seq { get; set; }
        public int turnNumber { get; set; }
        public string? phase { get; set; }
        public string kind { get; set; } = string.Empty;
        public string actor { get; set; } = "system";
        public string? actionType { get; set; }
        public string text { get; set; } = string.Empty;
        public string? subText { get; set; }
        public string? parentText { get; set; }
    }

    private sealed class EventsPayload
    {
        public bool ok { get; set; }
        public string? matchId { get; set; }
        public int turnNumber { get; set; }
        public int latestEventSeq { get; set; }
        public List<BattleLogEventRecord> events { get; set; } = new();
    }

    private const int MaxEvents = 1000;
    private static readonly object Sync = new();
    private static readonly List<BattleLogEventRecord> Events = new();
    private static readonly HashSet<object> SeenMains = new(ReferenceComparer.Instance);
    private static readonly HashSet<object> SeenSubs = new(ReferenceComparer.Instance);
    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);

    private static int _seq;
    private static int _currentTurn;
    private static string? _currentMatchId;

    public static int LatestSeq
    {
        get
        {
            lock (Sync)
            {
                return _seq;
            }
        }
    }

    public static int CurrentTurn
    {
        get
        {
            lock (Sync)
            {
                return _currentTurn;
            }
        }
    }

    public static void ApplyPatches(Harmony harmony)
    {
        var logType = typeof(BattleLog);

        var clearMethod = AccessTools.Method(logType, nameof(BattleLog.ClearLog));
        var addPhaseMethod = AccessTools.Method(logType, nameof(BattleLog.AddPhase));
        var addMainEntriesMethod = AccessTools.Method(logType, nameof(BattleLog.AddMainEntries));
        var onSubEntryAddedMethod = AccessTools.Method(logType, nameof(BattleLog.OnSubEntryAdded));

        if (clearMethod is not null)
        {
            harmony.Patch(clearMethod, postfix: new HarmonyMethod(typeof(BattleLogTracker), nameof(OnClearLogPostfix)));
        }
        if (addPhaseMethod is not null)
        {
            harmony.Patch(addPhaseMethod, postfix: new HarmonyMethod(typeof(BattleLogTracker), nameof(OnAddPhasePostfix)));
        }
        if (addMainEntriesMethod is not null)
        {
            harmony.Patch(addMainEntriesMethod, postfix: new HarmonyMethod(typeof(BattleLogTracker), nameof(OnAddMainEntriesPostfix)));
        }
        if (onSubEntryAddedMethod is not null)
        {
            harmony.Patch(onSubEntryAddedMethod, postfix: new HarmonyMethod(typeof(BattleLogTracker), nameof(OnSubEntryAddedPostfix)));
        }

        Metadata.Log.Info("BattleLogTracker Harmony patches applied.");
    }

    public static List<BattleLogEventRecord> GetEventsSince(int sinceSeq, bool includeSelf)
    {
        lock (Sync)
        {
            var result = new List<BattleLogEventRecord>();
            foreach (var e in Events)
            {
                if (e.seq <= sinceSeq) continue;
                if (!includeSelf && e.actor == "self") continue;
                result.Add(e);
            }
            return result;
        }
    }

    internal static bool IsHighSignalSelfEvent(BattleLogEventRecord e)
    {
        var act = e.actionType;
        if (!string.IsNullOrEmpty(act) &&
            (act.IndexOf("Draw", StringComparison.OrdinalIgnoreCase) >= 0 ||
             act.IndexOf("Prize", StringComparison.OrdinalIgnoreCase) >= 0 ||
             act.IndexOf("Coin", StringComparison.OrdinalIgnoreCase) >= 0 ||
             act.IndexOf("Flip", StringComparison.OrdinalIgnoreCase) >= 0 ||
             act.IndexOf("Reveal", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            return true;
        }

        var txt = e.text;
        if (string.IsNullOrEmpty(txt)) return false;
        return txt.IndexOf("drew", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("Prize", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("flipped", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("Heads", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("Tails", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("revealed", StringComparison.OrdinalIgnoreCase) >= 0 ||
               txt.IndexOf("added to", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static List<string>? GetCompactEventsSince(int sinceSeq, bool includeSelf)
    {
        lock (Sync)
        {
            var result = new List<string>();
            foreach (var e in Events)
            {
                if (e.seq <= sinceSeq) continue;
                if (!includeSelf && e.actor == "self" && !IsHighSignalSelfEvent(e)) continue;
                if (e.kind == "phase") continue;

                var tag = e.actor == "opponent" ? "OPP" : (e.actor == "system" ? "SYS" : "ME");
                var line = !string.IsNullOrWhiteSpace(e.subText)
                    ? $"[T{e.turnNumber} {tag}] {e.text} ({e.subText})"
                    : $"[T{e.turnNumber} {tag}] {e.text}";
                result.Add(line);
            }
            return result.Count > 0 ? result : null;
        }
    }

    public static void EnsureMatch(string? matchId)
    {
        if (string.IsNullOrEmpty(matchId)) return;
        lock (Sync)
        {
            if (!string.Equals(matchId, _currentMatchId, StringComparison.Ordinal))
            {
                Events.Clear();
                SeenMains.Clear();
                SeenSubs.Clear();
                _seq = 0;
                _currentTurn = 0;
                _currentMatchId = matchId;
            }
        }
    }

    public static object BuildEventsPayload(int sinceSeq, bool includeSelf)
    {
        EnsureMatch(ClientContext.SafeGetMatchManager()?.currentMatch?.matchID);
        lock (Sync)
        {
            return new EventsPayload
            {
                ok = true,
                matchId = _currentMatchId,
                turnNumber = _currentTurn,
                latestEventSeq = _seq,
                events = GetEventsSince(sinceSeq, includeSelf)
            };
        }
    }

    private static void OnClearLogPostfix()
    {
        lock (Sync)
        {
            Events.Clear();
            SeenMains.Clear();
            SeenSubs.Clear();
            _seq = 0;
            _currentTurn = 0;
            _currentMatchId = null;
        }
    }

    private static void OnAddPhasePostfix(IBattleLogPhaseData? newPhase)
    {
        if (newPhase is null) return;

        lock (Sync)
        {
            EnsureMatchScopeLocked();
            UpdateTurnLocked(newPhase);

            var text = CleanText(newPhase.PlainTextPhaseTitle, newPhase.PhaseTitle);
            if (string.IsNullOrEmpty(text)) return;

            AppendEventLocked(new BattleLogEventRecord
            {
                seq = ++_seq,
                turnNumber = _currentTurn,
                phase = newPhase.BattlePhase.ToString(),
                kind = "phase",
                actor = PhaseToActor(newPhase.BattlePhase),
                actionType = null,
                text = text,
                subText = null,
                parentText = null
            });
        }
    }

    private static void OnAddMainEntriesPostfix(IEnumerable<IBattleLogMainEntryData>? newMainEntries, IBattleLogPhaseData? parentPhase)
    {
        if (newMainEntries is null) return;

        lock (Sync)
        {
            EnsureMatchScopeLocked();
            UpdateTurnLocked(parentPhase);

            foreach (var entry in newMainEntries)
            {
                if (entry is null || !SeenMains.Add(entry)) continue;

                var text = CleanText(entry.PlainTextDisplayString, entry.DisplayString);
                if (!string.IsNullOrEmpty(text))
                {
                    AppendEventLocked(new BattleLogEventRecord
                    {
                        seq = ++_seq,
                        turnNumber = _currentTurn,
                        phase = parentPhase?.BattlePhase.ToString(),
                        kind = "main",
                        actor = InferActor(text, parentPhase),
                        actionType = entry.ActionType.ToString(),
                        text = text,
                        subText = null,
                        parentText = null
                    });
                }

                if (entry.SubEntries is not null)
                {
                    foreach (var sub in entry.SubEntries)
                    {
                        RecordSubEntryLocked(sub, entry, parentPhase);
                    }
                }
            }
        }
    }

    private static void OnSubEntryAddedPostfix(IBattleLogSubEntryData? newSubEntry, IBattleLogMainEntryData? mainEntry, IBattleLogPhaseData? phase)
    {
        if (newSubEntry is null) return;

        lock (Sync)
        {
            EnsureMatchScopeLocked();
            UpdateTurnLocked(phase);
            RecordSubEntryLocked(newSubEntry, mainEntry, phase);
        }
    }

    private static void RecordSubEntryLocked(IBattleLogSubEntryData? sub, IBattleLogMainEntryData? mainEntry, IBattleLogPhaseData? phase)
    {
        if (sub is null || !SeenSubs.Add(sub)) return;

        var text = CleanText(sub.PlainTextDisplayString, sub.DisplayString);
        var subText = CleanText(sub.PlainTextSubString, null);
        if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(subText)) return;

        var parentText = mainEntry is not null
            ? CleanText(mainEntry.PlainTextDisplayString, mainEntry.DisplayString)
            : null;
        if (string.IsNullOrEmpty(parentText))
        {
            parentText = null;
        }

        AppendEventLocked(new BattleLogEventRecord
        {
            seq = ++_seq,
            turnNumber = _currentTurn,
            phase = phase?.BattlePhase.ToString(),
            kind = "sub",
            actor = InferActor(!string.IsNullOrEmpty(text) ? text : subText, phase),
            actionType = sub.ActionType.ToString(),
            text = text,
            subText = string.IsNullOrEmpty(subText) ? null : subText,
            parentText = parentText
        });
    }

    private static void EnsureMatchScopeLocked()
    {
        var matchId = ClientContext.SafeGetMatchManager()?.currentMatch?.matchID;
        if (!string.IsNullOrEmpty(matchId) && !string.Equals(matchId, _currentMatchId, StringComparison.Ordinal))
        {
            Events.Clear();
            SeenMains.Clear();
            SeenSubs.Clear();
            _seq = 0;
            _currentTurn = 0;
            _currentMatchId = matchId;
        }
    }

    private static void UpdateTurnLocked(IBattleLogPhaseData? phase)
    {
        if (phase is null) return;
        var turn = phase.DisplayTurnNumber > 0 ? phase.DisplayTurnNumber : phase.TurnNumber;
        if (turn > 0)
        {
            _currentTurn = turn;
        }
    }

    private static void AppendEventLocked(BattleLogEventRecord record)
    {
        Events.Add(record);
        if (Events.Count > MaxEvents)
        {
            Events.RemoveAt(0);
        }
    }

    private static string InferActor(string text, IBattleLogPhaseData? phase)
    {
        try
        {
            var mm = ClientContext.SafeGetMatchManager();
            var match = mm?.currentMatch;
            var board = GameReflect.GetBoardState(match);
            var isP1 = match?.isPlayer1 ?? true;

            var selfName = mm?.currentPlayerEntity?.userName
                ?? (isP1 ? board?.player1?.userName : board?.player2?.userName);
            var oppName = match?.opPlayerInfo?.playerEntity?.userName
                ?? (isP1 ? board?.player2?.userName : board?.player1?.userName);

            if (!string.IsNullOrEmpty(selfName) && text.StartsWith(selfName, StringComparison.OrdinalIgnoreCase))
            {
                return "self";
            }
            if (!string.IsNullOrEmpty(oppName) && text.StartsWith(oppName, StringComparison.OrdinalIgnoreCase))
            {
                return "opponent";
            }
        }
        catch
        {
            // Fallback to phase actor below
        }

        return PhaseToActor(phase?.BattlePhase);
    }

    private static string PhaseToActor(PhaseType? phaseType) => phaseType switch
    {
        PhaseType.Player => "self",
        PhaseType.Opponent => "opponent",
        _ => "system"
    };

    internal static string CleanText(string? primary, string? fallback)
    {
        var raw = !string.IsNullOrWhiteSpace(primary) ? primary : fallback;
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return RichTextTagRegex.Replace(raw, string.Empty).Trim();
    }
}
