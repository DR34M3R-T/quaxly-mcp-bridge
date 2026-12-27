using MatchLogic;
using Newtonsoft.Json.Linq;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckHelpers
{
    internal static bool TryParseJsonBody(string body, out JObject json, out string? error)
    {
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            json = new JObject();
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }
    }

    internal static bool TryFindDeck(
        Dictionary<string, DeckInfo> decks,
        string? deckId,
        string? deckName,
        out DeckInfo? found,
        bool allowSubstringFallback = false)
    {
        if (!string.IsNullOrWhiteSpace(deckId) && decks.TryGetValue(deckId, out found))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(deckName))
        {
            found = decks.Values.FirstOrDefault(d =>
                string.Equals(d.deckName, deckName, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return true;

            if (allowSubstringFallback)
            {
                found = decks.Values.FirstOrDefault(d =>
                    !string.IsNullOrEmpty(d.deckName) &&
                    d.deckName.IndexOf(deckName, StringComparison.OrdinalIgnoreCase) >= 0);
                if (found is not null) return true;
            }
        }

        found = null;
        return false;
    }

    internal static string? SafeExportDeckText(DeckInfo d)
    {
        try
        {
            return DeckImportDataManager.instance?.DeckImportInfo?.ExportDeckToText(d);
        }
        catch
        {
            return null;
        }
    }

    internal static GameMode ParseGameMode(string? modeStr)
    {
        if (!string.IsNullOrWhiteSpace(modeStr) &&
            Enum.TryParse<GameMode>(modeStr, true, out var mode) &&
            mode != GameMode.NONE)
        {
            return mode;
        }
        return GameMode.Standard;
    }
}
