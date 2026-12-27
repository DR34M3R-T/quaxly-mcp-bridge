namespace Quaxly.McpBridge.Server;

internal static class QueryStringParser
{
    public static Dictionary<string, string> Parse(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var qIndex = path.IndexOf('?');
        if (qIndex < 0 || qIndex >= path.Length - 1) return result;

        var query = path.Substring(qIndex + 1);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = part.IndexOf('=');
            if (eqIndex <= 0) continue;
            var key = Uri.UnescapeDataString(part.Substring(0, eqIndex).Replace('+', ' '));
            var value = Uri.UnescapeDataString(part.Substring(eqIndex + 1).Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }
}
