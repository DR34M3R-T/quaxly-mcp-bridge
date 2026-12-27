using CardDatabase.DataAccess;
using MatchLogic;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Cards;

internal static class CollectionService
{
    public static object SearchCollectionPayload(
        string? query,
        IReadOnlyList<string> ids,
        string? setFilter,
        string? formatFilter,
        string? categoryFilter,
        bool ownedOnly,
        int limit)
    {
        var inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            return new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." };
        }

        var ownedProvider = inv.OwnedCardQuantityProvider;
        if (ownedProvider is null)
        {
            return new { ok = false, error = "OwnedCardQuantityProvider is not available yet." };
        }

        CardDatabaseManager? db;
        try
        {
            db = CardDatabaseManager.instance;
        }
        catch
        {
            db = null;
        }

        if (db is null)
        {
            return new { ok = false, error = "CardDatabaseManager is not available." };
        }

        bool hasIds = ids.Any(x => !string.IsNullOrWhiteSpace(x));
        bool hasQuery = !string.IsNullOrWhiteSpace(query);
        if (!hasIds && !hasQuery)
        {
            return new { ok = false, error = "Provide query or ids to search collection." };
        }

        int safeLimit = Math.Clamp(limit, 1, 100);
        var seen = new Dictionary<string, CardDataRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawId in ids)
        {
            if (string.IsNullOrWhiteSpace(rawId)) continue;
            var row = CardInfoService.TryGetCardRow(rawId.Trim());
            if (row is not null && !seen.ContainsKey(row.CardID))
            {
                seen[row.CardID] = row;
            }
        }

        if (hasQuery)
        {
            try
            {
                var matches = db.TryGetCardDataRowsFromDatabaseByKeyword(query!.Trim());
                if (matches is not null)
                {
                    foreach (var row in matches)
                    {
                        if (row is not null && !string.IsNullOrWhiteSpace(row.CardID) && !seen.ContainsKey(row.CardID))
                        {
                            seen[row.CardID] = row;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return new { ok = false, error = $"Collection search failed: {ex.Message}" };
            }
        }

        var qTrim = hasQuery ? query!.Trim() : null;
        var normalizedFormat = NormalizeFormatFilter(formatFilter);
        var dvm = DeckValidationManager.instance;
        if (!string.IsNullOrWhiteSpace(normalizedFormat) && dvm is null)
        {
            return new { ok = false, error = "DeckValidationManager is not initialized yet; cannot filter by format." };
        }
        var filtered = new List<(CardDataRow row, int owned, bool exactMatch, List<string> formats)>();

        foreach (var row in seen.Values)
        {
            int owned = 0;
            try
            {
                owned = ownedProvider.GetOwnedQuantityForCardOrZero(row.CardID);
            }
            catch
            {
                owned = 0;
            }

            if (ownedOnly && owned <= 0) continue;

            if (!string.IsNullOrWhiteSpace(setFilter))
            {
                var sf = setFilter.Trim();
                var setCode = row.CardSet?.SetCode;
                if (string.IsNullOrEmpty(setCode) ||
                    setCode.IndexOf(sf, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
            }

            var formats = new List<string>();
            if (dvm is not null)
            {
                if (SafeIsCardValidForMode(dvm, GameMode.Standard, row)) formats.Add("std");
                if (SafeIsCardValidForMode(dvm, GameMode.Expanded, row)) formats.Add("exp");
                if (SafeIsCardValidForMode(dvm, GameMode.TrainerTrials, row)) formats.Add("tt");
            }

            if (!string.IsNullOrWhiteSpace(normalizedFormat) && !formats.Contains(normalizedFormat))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(categoryFilter))
            {
                var cf = categoryFilter.Trim();
                if (string.Equals(cf, "Pokemon", StringComparison.OrdinalIgnoreCase))
                {
                    if (!row.IsPokemonCard()) continue;
                }
                else if (string.Equals(cf, "Trainer", StringComparison.OrdinalIgnoreCase))
                {
                    if (!row.IsTrainerCard()) continue;
                }
                else if (string.Equals(cf, "Energy", StringComparison.OrdinalIgnoreCase))
                {
                    if (!row.IsBasicEnergy() && !row.IsSpecialEnergy()) continue;
                }
                else
                {
                    var tag = CardInfoService.GetCardTagBySourceId(row.CardID);
                    if (!string.Equals(tag, cf, StringComparison.OrdinalIgnoreCase)) continue;
                }
            }

            bool exact = qTrim is not null &&
                         (string.Equals(row.EnglishCardName, qTrim, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(row.LocalizedCardName, qTrim, StringComparison.OrdinalIgnoreCase));
            filtered.Add((row, owned, exact, formats));
        }

        var ordered = filtered
            .OrderByDescending(x => x.exactMatch)
            .ThenByDescending(x => x.owned)
            .ThenBy(x => string.Equals(x.row.RegulationsSymbol, "WIP", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(x => x.row.RegulationsSymbol ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int totalMatches = ordered.Count;
        var cards = ordered
            .Take(safeLimit)
            .Select(x => new
            {
                cardId = x.row.CardID,
                name = !string.IsNullOrWhiteSpace(x.row.EnglishCardName) ? x.row.EnglishCardName : x.row.LocalizedCardName,
                setId = x.row.CardSet?.SetCode,
                displayNumber = x.row.DisplayCardNumber,
                regulation = x.row.RegulationsSymbol,
                formats = x.formats.Count > 0 ? x.formats : null,
                tag = CardInfoService.GetCardTagBySourceId(x.row.CardID),
                owned = x.owned
            })
            .ToList();

        return new
        {
            ok = true,
            totalMatches,
            count = cards.Count,
            cards
        };
    }

    internal static string? NormalizeFormatFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.Trim().ToLowerInvariant() switch
        {
            "std" or "standard" => "std",
            "exp" or "expanded" => "exp",
            "tt" or "trainertrials" or "trainer_trials" or "trainer-trials" => "tt",
            _ => raw.Trim().ToLowerInvariant()
        };
    }

    private static bool SafeIsCardValidForMode(DeckValidationManager dvm, GameMode mode, CardDataRow row)
    {
        try
        {
            return dvm.IsCardValidForGameMode(mode, row);
        }
        catch
        {
            return false;
        }
    }
}
