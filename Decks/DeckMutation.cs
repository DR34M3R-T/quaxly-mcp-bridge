using MatchLogic;
using Newtonsoft.Json.Linq;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckMutation
{
    public static object CreateDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, error = "UnityMainThreadDispatcher is not initialized." };
        }

        string? deckName;
        string? deckText;
        JObject? cardsObj;
        bool setActive;
        GameMode mode;
        try
        {
            var json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
            deckName = json.Value<string>("deckName")?.Trim();
            deckText = json.Value<string>("deckText");
            cardsObj = json["cards"] as JObject;
            setActive = json["setActive"] is { Type: not JTokenType.Null } saTok && saTok.Value<bool>();
            mode = DeckHelpers.ParseGameMode(json.Value<string>("gameMode"));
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
                    if (!DeckPatcher.TryParseDeckText(deckText, out cards, out invalidImportLines, out var parseErr))
                    {
                        tcs.TrySetResult(new { ok = false, error = parseErr, invalidImportLines });
                        return;
                    }
                }
                else
                {
                    if (!DeckPatcher.TryParseCardsMap(cardsObj!, out cards, out var mapErr))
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

                var validation = DeckValidator.ValidateAndCheckOwnership(inv, deck, mutateDeck: true);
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
                    deckText = DeckHelpers.SafeExportDeckText(persisted)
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

        if (!DeckHelpers.TryParseJsonBody(body, out var json, out var jsonErr))
        {
            return new { ok = false, error = jsonErr };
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

        var resolveError = TryResolveExactDeck(decks, deckId, deckName, "update", out var deck);
        if (resolveError is not null)
        {
            return resolveError;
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
            if (!DeckPatcher.TryParseDeckText(deckText, out updatedCards, out invalidImportLines, out var parseErr))
            {
                return new { ok = false, error = parseErr, invalidImportLines };
            }
        }
        else if (cardsObj is not null)
        {
            if (!DeckPatcher.TryParseCardsMap(cardsObj, out updatedCards, out var mapErr))
            {
                return new { ok = false, error = mapErr };
            }
        }
        else if (changesArr is not null)
        {
            if (!DeckPatcher.TryApplyChanges(updatedCards, changesArr, out var changeErr))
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

        var validation = DeckValidator.ValidateAndCheckOwnership(inv, deck, mutateDeck: true);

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
            deckText = DeckHelpers.SafeExportDeckText(deck)
        };
    }

    public static object DeleteDeck(string body)
    {
        var inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            return new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." };
        }

        if (!DeckHelpers.TryParseJsonBody(body, out var json, out var jsonErr))
        {
            return new { ok = false, error = jsonErr };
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

        var resolveError = TryResolveExactDeck(decks, deckId, deckName, "delete", out var found);
        if (resolveError is not null)
        {
            return resolveError;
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

    private static object? TryResolveExactDeck(
        Dictionary<string, DeckInfo> decks,
        string? deckId,
        string? deckName,
        string operation,
        out DeckInfo? found)
    {
        found = null;
        if (!string.IsNullOrWhiteSpace(deckId))
        {
            decks.TryGetValue(deckId, out found);
            return null;
        }

        if (!string.IsNullOrWhiteSpace(deckName))
        {
            var exactMatches = decks.Values
                .Where(d => string.Equals(d.deckName, deckName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exactMatches.Count == 1)
            {
                found = exactMatches[0];
                return null;
            }
            if (exactMatches.Count > 1)
            {
                return new
                {
                    ok = false,
                    error = "Multiple decks share that exact name; pass deckId instead.",
                    matches = exactMatches.Select(d => new { id = d.id, name = d.deckName }).ToList()
                };
            }

            var partial = decks.Values
                .Where(d => !string.IsNullOrEmpty(d.deckName) &&
                            d.deckName.IndexOf(deckName, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(5)
                .Select(d => new { id = d.id, name = d.deckName })
                .ToList();
            return new
            {
                ok = false,
                error = $"No deck matched that exact name (refusing substring {operation} for safety).",
                closeMatches = partial.Count > 0 ? partial : null
            };
        }

        return null;
    }
}
