namespace Quaxly.McpBridge.Match.State;

internal static class ShortIdRegistry
{
    private static readonly object Sync = new();
    private static string _matchId = string.Empty;
    private static int _entityCounter;
    private static int _actionCounter;

    private static readonly Dictionary<string, string> EntityToShort = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ShortToEntity = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ActionToShort = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ShortToAction = new(StringComparer.Ordinal);

    private static void EnsureMatch(string? matchId)
    {
        var key = matchId ?? string.Empty;
        if (!string.Equals(_matchId, key, StringComparison.Ordinal))
        {
            _matchId = key;
            _entityCounter = 0;
            _actionCounter = 0;
            EntityToShort.Clear();
            ShortToEntity.Clear();
            ActionToShort.Clear();
            ShortToAction.Clear();
        }
    }

    public static string ToEntityShortId(string? matchId, string? guid)
    {
        if (string.IsNullOrEmpty(guid) || guid.StartsWith("PRIVATE", StringComparison.Ordinal))
        {
            return guid ?? string.Empty;
        }

        lock (Sync)
        {
            EnsureMatch(matchId);
            if (EntityToShort.TryGetValue(guid, out var existing))
            {
                return existing;
            }
            var shortId = $"e{++_entityCounter}";
            EntityToShort[guid] = shortId;
            ShortToEntity[shortId] = guid;
            return shortId;
        }
    }

    public static string ToActionShortId(string? matchId, string? guid)
    {
        if (string.IsNullOrEmpty(guid))
        {
            return string.Empty;
        }

        lock (Sync)
        {
            EnsureMatch(matchId);
            if (ActionToShort.TryGetValue(guid, out var existing))
            {
                return existing;
            }
            var shortId = $"a{++_actionCounter}";
            ActionToShort[guid] = shortId;
            ShortToAction[shortId] = guid;
            return shortId;
        }
    }

    public static string? ResolveEntityId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return id;
        lock (Sync)
        {
            return ShortToEntity.TryGetValue(id, out var real) ? real : id;
        }
    }

    public static string? ResolveActionGuid(string? id)
    {
        if (string.IsNullOrEmpty(id)) return id;
        lock (Sync)
        {
            return ShortToAction.TryGetValue(id, out var real) ? real : id;
        }
    }
}
