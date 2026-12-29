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
            return ApiError.Fail("PlayerInventoryManager is not available (client not logged in yet).");
        }

        var ownedProvider = inv.OwnedCardQuantityProvider;
        if (ownedProvider is null)
        {
            return ApiError.Fail("OwnedCardQuantityProvider is not available yet.");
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
            return ApiError.Fail("CardDatabaseManager is not available.");
        }

        bool hasIds = ids.Any(x => !string.IsNullOrWhiteSpace(x));
        bool hasQuery = !string.IsNullOrWhiteSpace(query);
        if (!hasIds && !hasQuery)
        {
            return ApiError.Fail("Provide query or ids to search collection.");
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
                return ApiError.Fail($"Collection search failed: {ex.Message}");
            }
        }

        var qTrim = hasQuery ? query!.Trim() : null;
        var normalizedFormat = NormalizeFormatFilter(formatFilter);
        var dvm = DeckValidationManager.instance;
        if (!string.IsNullOrWhiteSpace(normalizedFormat) && dvm is null)
        {
            return ApiError.Fail("DeckValidationManager is not initialized yet; cannot filter by format.");
        }
        var filtered = new List<(CardDataRow row, int owned, bool exactMatch, List<string> formats, string tag)>();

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

            var tag = CardInfoService.GetCardTagBySourceId(row.CardID);
            if (!MatchesCategoryFilter(
                    categoryFilter,
                    row.IsPokemonCard(),
                    row.IsTrainerCard(),
                    row.IsBasicEnergy(),
                    row.IsSpecialEnergy(),
                    tag))
            {
                continue;
            }

            bool exact = qTrim is not null &&
                         (string.Equals(row.EnglishCardName, qTrim, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(row.LocalizedCardName, qTrim, StringComparison.OrdinalIgnoreCase));
            filtered.Add((row, owned, exact, formats, tag));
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
            .Select(x => new CollectionCardItem
            {
                cardId = x.row.CardID,
                name = !string.IsNullOrWhiteSpace(x.row.EnglishCardName) ? x.row.EnglishCardName : x.row.LocalizedCardName,
                setId = x.row.CardSet?.SetCode,
                displayNumber = x.row.DisplayCardNumber,
                regulation = x.row.RegulationsSymbol,
                formats = x.formats.Count > 0 ? x.formats : null,
                tag = x.tag,
                owned = x.owned
            })
            .ToList();

        return new CollectionSearchPayload
        {
            ok = true,
            totalMatches = totalMatches,
            count = cards.Count,
            cards = cards
        };
    }

    internal static bool MatchesCategoryFilter(
        string? categoryFilter,
        bool isPokemon,
        bool isTrainer,
        bool isBasicEnergy,
        bool isSpecialEnergy,
        string? tag)
    {
        if (string.IsNullOrWhiteSpace(categoryFilter)) return true;

        var normFilter = NormalizeCategoryToken(categoryFilter);
        if (normFilter.Length == 0) return true;

        if (normFilter is "pokemon" or "pokémon") return isPokemon;
        if (normFilter == "trainer") return isTrainer;
        if (normFilter == "energy") return isBasicEnergy || isSpecialEnergy;
        if (normFilter == "basicenergy") return isBasicEnergy;
        if (normFilter == "specialenergy") return isSpecialEnergy;

        var normTag = NormalizeCategoryToken(tag);
        if (normFilter is "basic" or "basicstage")
        {
            return isPokemon && normTag is "basic" or "basicstage";
        }

        return normTag.Length > 0 && string.Equals(normTag, normFilter, StringComparison.Ordinal);
    }

    private static string NormalizeCategoryToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var chars = new char[raw.Length];
        int count = 0;
        foreach (var ch in raw)
        {
            if (char.IsWhiteSpace(ch) || ch == '-' || ch == '_') continue;
            chars[count++] = char.ToLowerInvariant(ch);
        }
        return new string(chars, 0, count);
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
