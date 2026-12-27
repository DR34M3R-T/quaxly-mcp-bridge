using MatchLogic;
using Quaxly.McpBridge.Cards;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckQuery
{
    public static object GetDecksPayload(
        bool includeCards,
        string? filterDeckId = null,
        string? filterDeckName = null,
        int page = 1,
        int pageSize = 20,
        bool? validStandardOnly = null)
    {
        var inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            return ApiError.Fail("PlayerInventoryManager is not available (client not logged in yet).");
        }

        var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
        var decks = rawDecks ?? new Dictionary<string, DeckInfo>();

        var activeStandardId = inv.TryGetActiveDeck(GameMode.Standard, out var stdDeck) ? stdDeck?.id : null;
        var activeExpandedId = inv.TryGetActiveDeck(GameMode.Expanded, out var expDeck) ? expDeck?.id : null;
        var activeTrainerTrialsId = inv.TryGetActiveDeck(GameMode.TrainerTrials, out var ttDeck) ? ttDeck?.id : null;

        IEnumerable<DeckInfo> query = decks.Values;
        if (!string.IsNullOrWhiteSpace(filterDeckId))
        {
            query = query.Where(d => string.Equals(d.id, filterDeckId, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(filterDeckName))
        {
            var q = filterDeckName.Trim();
            query = query.Where(d =>
                !string.IsNullOrEmpty(d.deckName) &&
                d.deckName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        if (validStandardOnly == true)
        {
            query = query.Where(d => d.valid);
        }

        var ordered = query
            .OrderByDescending(d => d.id == activeStandardId)
            .ThenByDescending(d => d.starred)
            .ThenByDescending(d => d.lastPlayed)
            .ThenBy(d => d.deckName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int totalCount = ordered.Count;
        int safePage = Math.Max(1, page);
        int safePageSize = Math.Clamp(pageSize, 1, 50);
        int skip = (safePage - 1) * safePageSize;

        var pageDecks = ordered.Skip(skip).Take(safePageSize).ToList();
        bool runValidation = includeCards && pageDecks.Count <= 3;

        var list = pageDecks
            .Select(d => SerializeDeck(inv, d, activeStandardId, activeExpandedId, includeCards, runValidation))
            .ToList();

        int remainingCount = Math.Max(0, totalCount - (skip + list.Count));

        return new DeckListPayload
        {
            ok = true,
            activeDecks = new ActiveDecksInfo
            {
                Standard = activeStandardId,
                Expanded = activeExpandedId,
                TrainerTrials = activeTrainerTrialsId
            },
            totalCount = totalCount,
            page = safePage,
            pageSize = safePageSize,
            count = list.Count,
            remainingCount = remainingCount,
            hasMore = remainingCount > 0,
            decks = list
        };
    }

    public static object SelectDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return ApiError.Fail("UnityMainThreadDispatcher is not initialized.");
        }

        if (!DeckHelpers.TryParseJsonBody(body, out var json, out var jsonErr))
        {
            return ApiError.Fail(jsonErr);
        }

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var mode = DeckHelpers.ParseGameMode(json.Value<string>("gameMode"));

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                var inv = PlayerInventoryManager.instance;
                if (inv is null)
                {
                    tcs.TrySetResult(ApiError.Fail("PlayerInventoryManager is not available."));
                    return;
                }

                var rawDecks = new Dictionary<string, DeckInfo>();
                inv.GetCachedDecks(ref rawDecks);
                var decks = rawDecks ?? new Dictionary<string, DeckInfo>();
                if (!DeckHelpers.TryFindDeck(decks, deckId, deckName, out var deck, allowSubstringFallback: true) || deck is null)
                {
                    tcs.TrySetResult(ApiError.Fail("Deck not found. Call GET /decks to inspect available IDs and names."));
                    return;
                }

                inv.SetActiveDeck(mode, deck.id, success =>
                {
                    tcs.TrySetResult(new SelectDeckPayload
                    {
                        ok = success,
                        deckId = deck.id,
                        deckName = deck.deckName,
                        gameMode = mode.ToString(),
                        error = success ? null : "SetActiveDeck returned false"
                    });
                });
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(ApiError.Fail(ex.Message));
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(8)))
        {
            return ApiError.Fail("Timed out waiting for SetActiveDeck callback.");
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    private static DeckItemPayload SerializeDeck(
        PlayerInventoryManager inv,
        DeckInfo d,
        string? activeStandardId,
        string? activeExpandedId,
        bool includeCards,
        bool runValidation)
    {
        var item = new DeckItemPayload
        {
            id = d.id,
            name = d.deckName,
            size = d.size,
            validStandard = d.valid,
            validExpanded = d.validExpanded,
            starred = d.starred ? true : null,
            isActiveStandard = d.id == activeStandardId ? true : null
        };

        if (includeCards)
        {
            item.isActiveExpanded = d.id == activeExpandedId ? true : null;
            item.cards = d.cards;
            item.deckText = DeckHelpers.SafeExportDeckText(d);

            if (runValidation)
            {
                var validation = DeckValidator.ValidateAndCheckOwnership(inv, d, mutateDeck: false);
                item.playableModes = validation.PlayableModes;
                item.missingCards = validation.MissingCards.Count > 0 ? validation.MissingCards : null;
            }
        }
        else
        {
            var previewCards = GetPreviewCardNames(d, 2);
            item.previewCards = previewCards.Count > 0 ? previewCards : null;
        }

        return item;
    }

    private static List<string> GetPreviewCardNames(DeckInfo d, int maxDistinct)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (d.cards is null || d.cards.Count == 0) return result;

        // First pass: prefer Pokemon cards for recognizable archetype preview
        foreach (var kv in d.cards)
        {
            if (result.Count >= maxDistinct) break;
            var row = CardInfoService.TryGetCardRow(kv.Key);
            if (row is not null && row.IsPokemonCard())
            {
                var name = !string.IsNullOrWhiteSpace(row.EnglishCardName) ? row.EnglishCardName : row.LocalizedCardName;
                if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
                {
                    result.Add(name);
                }
            }
        }

        // Second pass: fill remaining slots with any distinct card names
        if (result.Count < maxDistinct)
        {
            foreach (var kv in d.cards)
            {
                if (result.Count >= maxDistinct) break;
                var name = CardInfoService.GetCardNameBySourceId(kv.Key);
                if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }
}
