using CardDatabase.DataAccess;
using MatchLogic;
using Newtonsoft.Json.Linq;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckMutationController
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

    public static object CreateDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, error = "UnityMainThreadDispatcher is not initialized." };
        }

        JObject json;
        string? deckName;
        string? deckText;
        JObject? cardsObj;
        bool setActive;
        GameMode mode;
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
            deckName = json.Value<string>("deckName")?.Trim();
            deckText = json.Value<string>("deckText");
            cardsObj = json["cards"] as JObject;
            setActive = json["setActive"] is { Type: not JTokenType.Null } saTok && saTok.Value<bool>();
            mode = ParseGameMode(json.Value<string>("gameMode"));
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"Invalid JSON: {ex.Message}" };
        }

        if (string.IsNullOrWhiteSpace(deckName))
        {
            return new { ok = false, error = "deckName is required." };
        }

        if (string.IsNullOrWhiteSpace(deckText) && cardsObj is null)
        {
            return new { ok = false, error = "Provide either deckText or cards map." };
        }

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        UnityMainThreadDispatcher.Instance().Enqueue(async () =>
        {
            try
            {
                var inv = PlayerInventoryManager.instance;
                if (inv is null)
                {
                    tcs.TrySetResult(new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." });
                    return;
                }

                Dictionary<string, int> cards;
                List<string> invalidImportLines = new();

                if (!string.IsNullOrWhiteSpace(deckText))
                {
                    if (!TryParseDeckText(deckText, out cards, out invalidImportLines, out var parseErr))
                    {
                        tcs.TrySetResult(new { ok = false, error = parseErr, invalidImportLines });
                        return;
                    }
                }
                else
                {
                    if (!TryParseCardsMap(cardsObj!, out cards, out var mapErr))
                    {
                        tcs.TrySetResult(new { ok = false, error = mapErr });
                        return;
                    }
                }

                var guid = Guid.NewGuid().ToString();
                var deck = new DeckInfo
                {
                    id = string.Empty,
                    DeckGuid = guid,
                    deckName = deckName,
                    cards = cards
                };

                var beforeIds = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var existing = new Dictionary<string, DeckInfo>();
                    inv.GetCachedDecks(ref existing);
                    if (existing is not null)
                    {
                        foreach (var key in existing.Keys) beforeIds.Add(key);
                        var sample = existing.Values.FirstOrDefault(d => !string.IsNullOrEmpty(d.deckBox));
                        if (sample is not null)
                        {
                            deck.deckBox = sample.deckBox;
                            deck.sleeve = sample.sleeve;
                            deck.coin = sample.coin;
                        }
                    }
                }
                catch
                {
                    // optional cosmetic defaults
                }

                var validation = ValidateAndCheckOwnership(inv, deck, mutateDeck: true);
                inv.UpdateDeck(deck);
                inv.SaveDecksToDisk(true);

                Exception? saveErr = null;
                try
                {
                    await inv.SaveDecksToServiceAsync(true);
                }
                catch (Exception ex)
                {
                    saveErr = ex;
                    Metadata.Log.Error($"CreateDeck: SaveDecksToServiceAsync failed: {ex.Message}");
                }

                DeckInfo persisted = deck;
                var afterDecks = new Dictionary<string, DeckInfo>();
                inv.GetCachedDecks(ref afterDecks);
                if (afterDecks is not null)
                {
                    persisted =
                        afterDecks.Values.FirstOrDefault(d => !string.IsNullOrEmpty(d.id) && !beforeIds.Contains(d.id) && string.Equals(d.DeckGuid, guid, StringComparison.OrdinalIgnoreCase)) ??
                        afterDecks.Values.FirstOrDefault(d => !string.IsNullOrEmpty(d.id) && !beforeIds.Contains(d.id) && string.Equals(d.deckName, deck.deckName, StringComparison.OrdinalIgnoreCase)) ??
                        afterDecks.Values.FirstOrDefault(d => !string.IsNullOrEmpty(d.id) && !beforeIds.Contains(d.id)) ??
                        deck;
                }

                if (saveErr is not null || string.IsNullOrEmpty(persisted.id))
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        created = false,
                        error = saveErr is not null
                            ? $"Failed to sync new deck to server: {saveErr.Message}"
                            : "Deck save completed without a valid server deckId."
                    });
                    return;
                }

                bool? setActiveSuccess = null;
                if (setActive)
                {
                    var activeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    inv.SetActiveDeck(mode, persisted.id, success => activeTcs.TrySetResult(success));
                    var finished = await Task.WhenAny(activeTcs.Task, Task.Delay(3000));
                    setActiveSuccess = finished == activeTcs.Task && await activeTcs.Task;
                    if (setActiveSuccess == false)
                    {
                        Metadata.Log.Error($"CreateDeck: SetActiveDeck failed or timed out for {persisted.id}");
                    }
                }

                tcs.TrySetResult(new
                {
                    ok = true,
                    created = true,
                    deckId = persisted.id,
                    deckName = persisted.deckName,
                    size = persisted.size,
                    setActiveSuccess,
                    playableModes = validation.playableModes,
                    missingCards = validation.missingCards.Count > 0 ? validation.missingCards : null,
                    validationErrors = validation.validationErrors.Count > 0 ? validation.validationErrors : null,
                    invalidImportLines = invalidImportLines.Count > 0 ? invalidImportLines : null,
                    deckText = SafeExportDeckText(persisted)
                });
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new { ok = false, error = $"Failed to save deck: {ex.Message}" });
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(10)))
        {
            return new { ok = false, error = "Timed out waiting for deck save to complete." };
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    public static object UpdateDeck(string body)
    {
        var inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            return new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." };
        }

        JObject json;
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"Invalid JSON: {ex.Message}" };
        }

        var deckId = json.Value<string>("deckId")?.Trim();
        var deckName = json.Value<string>("deckName")?.Trim();
        var newName = json.Value<string>("newName")?.Trim();
        var deckText = json.Value<string>("deckText");
        var cardsObj = json["cards"] as JObject;
        var changesArr = json["changes"] as JArray;

        if (string.IsNullOrWhiteSpace(deckId) && string.IsNullOrWhiteSpace(deckName))
        {
            return new { ok = false, error = "Provide exact deckId or exact deckName to locate the deck." };
        }

        var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
        var decks = rawDecks ?? new Dictionary<string, DeckInfo>();

        DeckInfo? deck = null;
        if (!string.IsNullOrWhiteSpace(deckId))
        {
            decks.TryGetValue(deckId, out deck);
        }
        else if (!string.IsNullOrWhiteSpace(deckName))
        {
            var exactMatches = decks.Values
                .Where(d => string.Equals(d.deckName, deckName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exactMatches.Count == 1)
            {
                deck = exactMatches[0];
            }
            else if (exactMatches.Count > 1)
            {
                return new
                {
                    ok = false,
                    error = "Multiple decks share that exact name; pass deckId instead.",
                    matches = exactMatches.Select(d => new { id = d.id, name = d.deckName }).ToList()
                };
            }
            else
            {
                var partial = decks.Values
                    .Where(d => !string.IsNullOrEmpty(d.deckName) &&
                                d.deckName.IndexOf(deckName, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(5)
                    .Select(d => new { id = d.id, name = d.deckName })
                    .ToList();
                return new
                {
                    ok = false,
                    error = "No deck matched that exact name (refusing substring update for safety).",
                    closeMatches = partial.Count > 0 ? partial : null
                };
            }
        }

        if (deck is null)
        {
            return new { ok = false, error = "Target deck not found." };
        }

        int mutationModes = (!string.IsNullOrWhiteSpace(deckText) ? 1 : 0)
            + (cardsObj is not null ? 1 : 0)
            + (changesArr is not null ? 1 : 0);
        if (mutationModes > 1)
        {
            return new { ok = false, error = "Provide at most one of deckText, cards, or changes." };
        }

        List<string> invalidImportLines = new();
        Dictionary<string, int> updatedCards = deck.cards is not null
            ? new Dictionary<string, int>(deck.cards, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(deckText))
        {
            if (!TryParseDeckText(deckText, out updatedCards, out invalidImportLines, out var parseErr))
            {
                return new { ok = false, error = parseErr, invalidImportLines };
            }
        }
        else if (cardsObj is not null)
        {
            if (!TryParseCardsMap(cardsObj, out updatedCards, out var mapErr))
            {
                return new { ok = false, error = mapErr };
            }
        }
        else if (changesArr is not null)
        {
            if (!TryApplyChanges(updatedCards, changesArr, out var changeErr))
            {
                return new { ok = false, error = changeErr };
            }
            if (updatedCards.Count == 0)
            {
                return new { ok = false, error = "Changes produced an empty deck (0 cards)." };
            }
        }

        // Snapshot cached fields so we can roll back if SaveDeck throws.
        var origName = deck.deckName;
        var origCards = deck.cards;
        var origValid = deck.valid;
        var origValidExpanded = deck.validExpanded;

        if (!string.IsNullOrWhiteSpace(newName))
        {
            deck.deckName = newName;
        }
        deck.cards = updatedCards;

        var validation = ValidateAndCheckOwnership(inv, deck, mutateDeck: true);

        try
        {
            inv.SaveDeck(deck);
        }
        catch (Exception ex)
        {
            deck.deckName = origName;
            deck.cards = origCards;
            deck.valid = origValid;
            deck.validExpanded = origValidExpanded;
            return new { ok = false, error = $"Failed to update deck: {ex.Message}" };
        }

        return new
        {
            ok = true,
            updated = true,
            deckId = deck.id,
            deckName = deck.deckName,
            size = deck.size,
            playableModes = validation.playableModes,
            missingCards = validation.missingCards.Count > 0 ? validation.missingCards : null,
            validationErrors = validation.validationErrors.Count > 0 ? validation.validationErrors : null,
            invalidImportLines = invalidImportLines.Count > 0 ? invalidImportLines : null,
            deckText = SafeExportDeckText(deck)
        };
    }

    public static object DeleteDeck(string body)
    {
        var inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            return new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." };
        }

        JObject json;
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"Invalid JSON: {ex.Message}" };
        }

        var deckId = json.Value<string>("deckId")?.Trim();
        var deckName = json.Value<string>("deckName")?.Trim();
        if (string.IsNullOrWhiteSpace(deckId) && string.IsNullOrWhiteSpace(deckName))
        {
            return new { ok = false, error = "Provide exact deckId or exact deckName to delete a deck." };
        }

        var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
        var decks = rawDecks ?? new Dictionary<string, DeckInfo>();

        DeckInfo? found = null;
        if (!string.IsNullOrWhiteSpace(deckId))
        {
            decks.TryGetValue(deckId, out found);
        }
        else if (!string.IsNullOrWhiteSpace(deckName))
        {
            var exactMatches = decks.Values
                .Where(d => string.Equals(d.deckName, deckName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exactMatches.Count == 1)
            {
                found = exactMatches[0];
            }
            else if (exactMatches.Count > 1)
            {
                return new
                {
                    ok = false,
                    error = "Multiple decks share that exact name; pass deckId instead.",
                    matches = exactMatches.Select(d => new { id = d.id, name = d.deckName }).ToList()
                };
            }
            else
            {
                var partial = decks.Values
                    .Where(d => !string.IsNullOrEmpty(d.deckName) &&
                                d.deckName.IndexOf(deckName, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(5)
                    .Select(d => new { id = d.id, name = d.deckName })
                    .ToList();
                return new
                {
                    ok = false,
                    error = "No deck matched that exact name (refusing substring delete for safety).",
                    closeMatches = partial.Count > 0 ? partial : null
                };
            }
        }

        if (found is null)
        {
            return new { ok = false, error = "Deck not found." };
        }

        try
        {
            inv.DeleteDeckInInventory(found);
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"Failed to delete deck: {ex.Message}" };
        }

        return new
        {
            ok = true,
            deleted = true,
            deckId = found.id,
            deckName = found.deckName
        };
    }

    private static bool TryParseDeckText(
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

    private static bool TryParseCardsMap(
        JObject cardsObj,
        out Dictionary<string, int> cards,
        out string? error)
    {
        cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        error = null;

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
            var row = CardInfoService.TryGetCardRow(cardId);
            if (row is null)
            {
                error = $"Unknown cardId '{cardId}'.";
                return false;
            }

            cards[row.CardID] = qty;
        }

        if (cards.Count == 0)
        {
            error = "cards map produced an empty deck.";
            return false;
        }

        return true;
    }

    private static bool TryApplyChanges(
        Dictionary<string, int> cards,
        JArray changesArr,
        out string? error)
    {
        error = null;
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
                    var row = CardInfoService.TryGetCardRow(cardId);
                    if (row is null)
                    {
                        error = $"changes[{i}]: unknown cardId '{cardId}'.";
                        return false;
                    }
                    cards[row.CardID] = (cards.TryGetValue(row.CardID, out var cur) ? cur : 0) + delta;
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
                        var row = CardInfoService.TryGetCardRow(cardId);
                        if (row is null)
                        {
                            error = $"changes[{i}]: unknown cardId '{cardId}'.";
                            return false;
                        }
                        cards[row.CardID] = count.Value;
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
                    var toRow = CardInfoService.TryGetCardRow(toCardId);
                    if (toRow is null)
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
                    cards[toRow.CardID] = (cards.TryGetValue(toRow.CardID, out var toCur) ? toCur : 0) + moveQty;
                    break;
                }
                default:
                    error = $"changes[{i}]: unsupported op '{op}'. Use add, remove, set, or replace.";
                    return false;
            }
        }

        return true;
    }

    internal static (
        bool validStandard,
        bool validExpanded,
        bool validTrainerTrials,
        bool validIgnoreUnowned,
        object playableModes,
        List<object> missingCards,
        List<string> validationErrors)
        ValidateAndCheckOwnership(PlayerInventoryManager inv, DeckInfo deck, bool mutateDeck = true)
    {
        bool validStandard = false;
        bool validStandardIgnoreUnowned = false;
        bool validExpanded = false;
        bool validExpandedIgnoreUnowned = false;
        bool validTrainerTrials = false;
        bool validTrainerTrialsIgnoreUnowned = false;
        var missingCards = new List<object>();
        var validationErrors = new List<string>();

        var ownedProvider = inv.OwnedCardQuantityProvider;
        if (ownedProvider is not null && deck.cards is not null)
        {
            foreach (var kv in deck.cards)
            {
                var row = CardInfoService.TryGetCardRow(kv.Key);
                if (row?.IsBasicEnergy() == true) continue;

                int owned = 0;
                try
                {
                    owned = ownedProvider.GetOwnedQuantityForCardOrZero(kv.Key);
                }
                catch
                {
                    owned = 0;
                }

                if (owned < kv.Value)
                {
                    missingCards.Add(new
                    {
                        cardId = kv.Key,
                        name = CardInfoService.GetCardNameBySourceId(kv.Key),
                        needed = kv.Value,
                        owned
                    });
                }
            }
        }

        var dvm = DeckValidationManager.instance;
        if (dvm is not null)
        {
            try
            {
                validStandard = dvm.ValidateDeck(deck, GameMode.Standard, out var validPkg);
                if (mutateDeck) deck.valid = validStandard;
                if (validPkg.entries is not null)
                {
                    foreach (var entry in validPkg.entries)
                    {
                        validationErrors.Add(entry.ToString());
                    }
                }
            }
            catch (Exception ex)
            {
                validationErrors.Add($"Validation error: {ex.Message}");
            }

            try
            {
                validStandardIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.Standard, out _);
            }
            catch
            {
                validStandardIgnoreUnowned = validStandard;
            }

            try
            {
                validExpanded = dvm.ValidateDeck(deck, GameMode.Expanded, out _);
                if (mutateDeck) deck.validExpanded = validExpanded;
            }
            catch
            {
                validExpanded = false;
            }

            try
            {
                validExpandedIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.Expanded, out _);
            }
            catch
            {
                validExpandedIgnoreUnowned = validExpanded;
            }

            try
            {
                validTrainerTrials = dvm.ValidateDeck(deck, GameMode.TrainerTrials, out _);
            }
            catch
            {
                validTrainerTrials = false;
            }

            try
            {
                validTrainerTrialsIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.TrainerTrials, out _);
            }
            catch
            {
                validTrainerTrialsIgnoreUnowned = validTrainerTrials;
            }
        }
        else
        {
            validationErrors.Add("DeckValidationManager is not initialized for full validation.");
            validStandard = deck.size == 60 && missingCards.Count == 0;
            validStandardIgnoreUnowned = deck.size == 60;
        }

        var validRule = new List<string>();
        if (validStandard) validRule.Add("std");
        if (validExpanded) validRule.Add("exp");
        if (validTrainerTrials) validRule.Add("tt");

        var friendMatch = new List<string>();
        if (validStandardIgnoreUnowned) friendMatch.Add("std");
        if (validExpandedIgnoreUnowned) friendMatch.Add("exp");

        var playableModes = new
        {
            validRule,
            friendMatch,
            testDeck = validStandardIgnoreUnowned || validExpandedIgnoreUnowned || validTrainerTrialsIgnoreUnowned || deck.size == 60
        };

        return (
            validStandard,
            validExpanded,
            validTrainerTrials,
            validStandardIgnoreUnowned,
            playableModes,
            missingCards,
            validationErrors);
    }

    private static string? SafeExportDeckText(DeckInfo d)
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

    private static bool TryFindDeck(Dictionary<string, DeckInfo> decks, string? deckId, string? deckName, out DeckInfo? found)
    {
        if (!string.IsNullOrWhiteSpace(deckId) && decks.TryGetValue(deckId, out found))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(deckName))
        {
            found = decks.Values.FirstOrDefault(d => string.Equals(d.deckName, deckName, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return true;

            found = decks.Values.FirstOrDefault(d =>
                !string.IsNullOrEmpty(d.deckName) &&
                d.deckName.IndexOf(deckName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (found is not null) return true;
        }

        found = null;
        return false;
    }

    private static string? NormalizeFormatFilter(string? raw)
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

    private static GameMode ParseGameMode(string? modeStr)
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
