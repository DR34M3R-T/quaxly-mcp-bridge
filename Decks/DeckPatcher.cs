using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Cards;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckPatcher
{
    private static string? DefaultResolveCardId(string cardId) => CardInfoService.TryGetCardRow(cardId)?.CardID;

    internal static bool TryParseDeckText(
        string deckText,
        out Dictionary<string, int> cards,
        out List<string> invalidLines,
        out string? error)
    {
        cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        invalidLines = new List<string>();
        error = null;

        var importService = DeckImportDataManager.instance?.DeckImportInfo?.DeckImportService;
        if (importService is null)
        {
            error = "DeckImportService is not available yet.";
            return false;
        }

        var imported = importService.TryImportDeck(deckText, () => new DeckInfo(), null);
        if (imported.invalidCards is not null)
        {
            foreach (var bad in imported.invalidCards)
            {
                if (bad is not null) invalidLines.Add(bad.ToString());
            }
        }

        if (imported.deckInfo?.cards is not null)
        {
            foreach (var kv in imported.deckInfo.cards)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0)
                {
                    cards[kv.Key] = kv.Value;
                }
            }
        }

        if (cards.Count == 0)
        {
            error = "No valid cards could be imported from deckText.";
            return false;
        }

        return true;
    }

    internal static bool TryParseCardsMap(
        JObject cardsObj,
        out Dictionary<string, int> cards,
        out string? error,
        Func<string, string?>? resolveCardId = null)
    {
        cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        error = null;
        var resolver = resolveCardId ?? DefaultResolveCardId;

        foreach (var prop in cardsObj.Properties())
        {
            var cardId = prop.Name.Trim();
            int qty;
            try
            {
                qty = prop.Value.Value<int>();
            }
            catch
            {
                error = $"Invalid quantity for card '{cardId}'.";
                return false;
            }

            if (qty <= 0) continue;
            var resolvedId = resolver(cardId);
            if (resolvedId is null)
            {
                error = $"Unknown cardId '{cardId}'.";
                return false;
            }

            cards[resolvedId] = qty;
        }

        if (cards.Count == 0)
        {
            error = "cards map produced an empty deck.";
            return false;
        }

        return true;
    }

    internal static bool TryApplyChanges(
        Dictionary<string, int> cards,
        JArray changesArr,
        out string? error,
        Func<string, string?>? resolveCardId = null)
    {
        error = null;
        var resolver = resolveCardId ?? DefaultResolveCardId;

        for (int i = 0; i < changesArr.Count; i++)
        {
            if (changesArr[i] is not JObject ch)
            {
                error = $"changes[{i}] must be an object.";
                return false;
            }

            var op = ch.Value<string>("op")?.Trim().ToLowerInvariant();
            var cardId = ch.Value<string>("cardId")?.Trim();
            var fromCardId = ch.Value<string>("fromCardId")?.Trim();
            var toCardId = ch.Value<string>("toCardId")?.Trim();
            int? count = null;
            var countTok = ch["count"];
            if (countTok is not null && countTok.Type != JTokenType.Null)
            {
                try
                {
                    count = countTok.Value<int>();
                }
                catch
                {
                    error = $"changes[{i}]: count must be an integer.";
                    return false;
                }
            }

            switch (op)
            {
                case "add":
                {
                    if (string.IsNullOrWhiteSpace(cardId))
                    {
                        error = $"changes[{i}]: add requires cardId.";
                        return false;
                    }
                    int delta = count ?? 1;
                    if (delta <= 0)
                    {
                        error = $"changes[{i}]: add count must be > 0.";
                        return false;
                    }
                    var resolvedId = resolver(cardId);
                    if (resolvedId is null)
                    {
                        error = $"changes[{i}]: unknown cardId '{cardId}'.";
                        return false;
                    }
                    cards[resolvedId] = (cards.TryGetValue(resolvedId, out var cur) ? cur : 0) + delta;
                    break;
                }
                case "remove":
                {
                    if (string.IsNullOrWhiteSpace(cardId))
                    {
                        error = $"changes[{i}]: remove requires cardId.";
                        return false;
                    }
                    int delta = count ?? 1;
                    if (delta <= 0)
                    {
                        error = $"changes[{i}]: remove count must be > 0.";
                        return false;
                    }
                    if (!cards.TryGetValue(cardId, out var cur))
                    {
                        error = $"changes[{i}]: cardId '{cardId}' is not in this deck.";
                        return false;
                    }
                    int next = cur - delta;
                    if (next <= 0) cards.Remove(cardId);
                    else cards[cardId] = next;
                    break;
                }
                case "set":
                {
                    if (string.IsNullOrWhiteSpace(cardId) || !count.HasValue)
                    {
                        error = $"changes[{i}]: set requires cardId and count.";
                        return false;
                    }
                    if (count.Value <= 0)
                    {
                        cards.Remove(cardId);
                    }
                    else
                    {
                        var resolvedId = resolver(cardId);
                        if (resolvedId is null)
                        {
                            error = $"changes[{i}]: unknown cardId '{cardId}'.";
                            return false;
                        }
                        cards[resolvedId] = count.Value;
                    }
                    break;
                }
                case "replace":
                {
                    if (string.IsNullOrWhiteSpace(fromCardId) || string.IsNullOrWhiteSpace(toCardId))
                    {
                        error = $"changes[{i}]: replace requires fromCardId and toCardId.";
                        return false;
                    }
                    if (!cards.TryGetValue(fromCardId, out var cur) || cur <= 0)
                    {
                        error = $"changes[{i}]: fromCardId '{fromCardId}' is not in this deck.";
                        return false;
                    }
                    var resolvedToId = resolver(toCardId);
                    if (resolvedToId is null)
                    {
                        error = $"changes[{i}]: unknown toCardId '{toCardId}'.";
                        return false;
                    }
                    int moveQty = count.HasValue ? Math.Min(count.Value, cur) : cur;
                    if (moveQty <= 0)
                    {
                        error = $"changes[{i}]: replace count must be > 0.";
                        return false;
                    }
                    int rem = cur - moveQty;
                    if (rem <= 0) cards.Remove(fromCardId);
                    else cards[fromCardId] = rem;
                    cards[resolvedToId] = (cards.TryGetValue(resolvedToId, out var toCur) ? toCur : 0) + moveQty;
                    break;
                }
                default:
                    error = $"changes[{i}]: unsupported op '{op}'. Use add, remove, set, or replace.";
                    return false;
            }
        }

        return true;
    }
}
