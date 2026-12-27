using MatchLogic;
using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Match;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckController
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
            return new { ok = false, error = "PlayerInventoryManager is not available (client not logged in yet)." };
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

        return new
        {
            ok = true,
            activeDecks = new
            {
                Standard = activeStandardId,
                Expanded = activeExpandedId,
                TrainerTrials = activeTrainerTrialsId
            },
            totalCount,
            page = safePage,
            pageSize = safePageSize,
            count = list.Count,
            remainingCount,
            hasMore = remainingCount > 0,
            decks = list
        };
    }

    public static object SelectDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, error = "UnityMainThreadDispatcher is not initialized." };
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

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var mode = ParseGameMode(json.Value<string>("gameMode"));

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                var inv = PlayerInventoryManager.instance;
                if (inv is null)
                {
                    tcs.TrySetResult(new { ok = false, error = "PlayerInventoryManager is not available." });
                    return;
                }

                var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
                var decks = rawDecks ?? new Dictionary<string, DeckInfo>();
                if (!TryFindDeck(decks, deckId, deckName, out var deck) || deck is null)
                {
                    tcs.TrySetResult(new { ok = false, error = "Deck not found. Call GET /decks to inspect available IDs and names." });
                    return;
                }

                inv.SetActiveDeck(mode, deck.id, success =>
                {
                    tcs.TrySetResult(new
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
                tcs.TrySetResult(new { ok = false, error = ex.Message });
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(8)))
        {
            return new { ok = false, error = "Timed out waiting for SetActiveDeck callback." };
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    public static object StartTestDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, error = "UnityMainThreadDispatcher is not initialized." };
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

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var aiDeckId = json.Value<string>("aiDeckId");
        var aiDeckName = json.Value<string>("aiDeckName");
        var enableTimers = json.Value<bool?>("enableTimers") ?? false;
        var mode = ParseGameMode(json.Value<string>("gameMode"));

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? resolvedDeckId = null;

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                if (BoardSerializer.SafeGetMatchManager()?.currentMatch is not null)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in an active match." });
                    return;
                }

                if (!BoardSerializer.IsLobbyReady())
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        error = $"Client lobby is not ready yet (scene={BoardSerializer.GetActiveSceneName()}). Wait until GET /health reports inLobby=true."
                    });
                    return;
                }

                var inv = PlayerInventoryManager.instance;
                if (inv is null)
                {
                    tcs.TrySetResult(new { ok = false, error = "PlayerInventoryManager is not available." });
                    return;
                }

                var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
                var decks = rawDecks ?? new Dictionary<string, DeckInfo>();

                DeckInfo? userDeck = null;
                if (!string.IsNullOrWhiteSpace(deckId) || !string.IsNullOrWhiteSpace(deckName))
                {
                    if (!TryFindDeck(decks, deckId, deckName, out userDeck) || userDeck is null)
                    {
                        tcs.TrySetResult(new { ok = false, error = "Requested user deck not found." });
                        return;
                    }
                }
                else if (!inv.TryGetActiveDeck(mode, out userDeck) || userDeck is null)
                {
                    tcs.TrySetResult(new { ok = false, error = $"No active deck set for {mode}, and no deckId/deckName was provided." });
                    return;
                }

                resolvedDeckId = userDeck.id;

                if (!string.IsNullOrWhiteSpace(aiDeckId) || !string.IsNullOrWhiteSpace(aiDeckName))
                {
                    if (!TryFindDeck(decks, aiDeckId, aiDeckName, out var aiDeck) || aiDeck is null)
                    {
                        tcs.TrySetResult(new { ok = false, error = "Requested AI deck not found." });
                        return;
                    }
                    OfflineMatchInitiator.SetAISettings(aiDeck);
                }

                void OnDeckInvalid()
                {
                    try { RainierManager.instance?.popupBlocker?.Hide(); } catch { }
                    tcs.TrySetResult(new { ok = false, error = $"Deck '{userDeck.deckName}' is invalid for {mode}." });
                }

                void OnMatchCreated(PlayerDetails[] players)
                {
                    try
                    {
                        OfflineMatchInitiator.BeginTransitionToOfflineMatchScene(false);
                        tcs.TrySetResult(new
                        {
                            ok = true,
                            started = true,
                            deckId = userDeck.id,
                            deckName = userDeck.deckName,
                            gameMode = mode.ToString()
                        });
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(new { ok = false, error = $"Match created but scene transition failed: {ex.Message}" });
                    }
                }

                void OnJoinError(NetworkMatchController.MatchmakeErrorContext ctx, SharedLogicUtils.DataTypes.ErrorResponse err)
                {
                    try { RainierManager.instance?.popupBlocker?.Hide(); } catch { }
                    tcs.TrySetResult(new { ok = false, error = $"Failed to start Test Deck: {err?.ToString() ?? ctx.ToString()}" });
                }

                var routine = OfflineMatchInitiator.SwitchOfflineAndPlay(
                    userDeck,
                    OnDeckInvalid,
                    OnMatchCreated,
                    OnJoinError,
                    mode,
                    enableTimers);

                UnityMainThreadDispatcher.Instance().StartCoroutine(routine);
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new { ok = false, error = ex.Message });
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(10)))
        {
            return new
            {
                ok = true,
                started = true,
                pending = true,
                deckId = resolvedDeckId,
                message = "Test Deck coroutine started; poll /health or /state until inMatch is true."
            };
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    public static object StartMatchmaking(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, error = "UnityMainThreadDispatcher is not initialized." };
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

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var mode = ParseGameMode(json.Value<string>("gameMode"));
        var gameplayTypeStr = json.Value<string>("gameplayType");
        var gameplayType = GameplayType.Ranked;
        if (!string.IsNullOrWhiteSpace(gameplayTypeStr))
        {
            if (!Enum.TryParse<GameplayType>(gameplayTypeStr, true, out var parsedGt) ||
                (parsedGt != GameplayType.Ranked && parsedGt != GameplayType.Casual))
            {
                return new { ok = false, error = $"Invalid gameplayType '{gameplayTypeStr}'. Supported: Ranked, Casual." };
            }
            gameplayType = parsedGt;
        }

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                if (BoardSerializer.SafeGetMatchManager()?.currentMatch is not null)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in an active match." });
                    return;
                }

                if (NetworkMatchController.inMatchQueue)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in matchmaking queue." });
                    return;
                }

                if (!BoardSerializer.IsLobbyReady())
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        error = $"Client lobby is not ready yet (scene={BoardSerializer.GetActiveSceneName()}). Wait until GET /health reports inLobby=true."
                    });
                    return;
                }

                var inv = PlayerInventoryManager.instance;
                if (inv is null)
                {
                    tcs.TrySetResult(new { ok = false, error = "PlayerInventoryManager is not available." });
                    return;
                }

                var rawDecks = new Dictionary<string, DeckInfo>();
                inv.GetCachedDecks(ref rawDecks);
                var decks = rawDecks ?? new Dictionary<string, DeckInfo>();

                DeckInfo? userDeck = null;
                if (!string.IsNullOrWhiteSpace(deckId) || !string.IsNullOrWhiteSpace(deckName))
                {
                    if (!TryFindDeck(decks, deckId, deckName, out userDeck) || userDeck is null)
                    {
                        tcs.TrySetResult(new { ok = false, error = "Requested deck not found." });
                        return;
                    }
                }
                else if (!inv.TryGetActiveDeck(mode, out userDeck) || userDeck is null)
                {
                    tcs.TrySetResult(new { ok = false, error = $"No active deck set for {mode}, and no deckId/deckName was provided." });
                    return;
                }

                if (gameplayType == GameplayType.Ranked && mode != GameMode.Standard)
                {
                    tcs.TrySetResult(new { ok = false, error = "Ranked matchmaking only supports Standard format." });
                    return;
                }

                bool validOwned;
                bool validIgnoreUnowned;
                var dvm = DeckValidationManager.instance;
                if (dvm is not null)
                {
                    validOwned = dvm.ValidateDeck(userDeck, mode, out _);
                    validIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(userDeck, mode, out _);
                }
                else
                {
                    validOwned = mode switch
                    {
                        GameMode.Standard => userDeck.valid,
                        GameMode.Expanded => userDeck.validExpanded,
                        _ => true
                    };
                    validIgnoreUnowned = false;
                }

                if (!validOwned)
                {
                    if (validIgnoreUnowned)
                    {
                        tcs.TrySetResult(new
                        {
                            ok = false,
                            error = $"Deck '{userDeck.deckName}' contains unowned cards and cannot enter {gameplayType} ({mode}), though it is playable in Test Deck and Friend Match."
                        });
                        return;
                    }
                    tcs.TrySetResult(new { ok = false, error = $"Deck '{userDeck.deckName}' is not valid for {mode}." });
                    return;
                }

                inv.SetActiveDeck(mode, userDeck.id, success =>
                {
                    try
                    {
                        if (!success)
                        {
                            tcs.TrySetResult(new { ok = false, error = $"SetActiveDeck failed for '{userDeck.deckName}'." });
                            return;
                        }

                        HUBRankedController? hrc = null;
                        IMatchmakingOverlay? overlay = null;
                        try
                        {
                            hrc = UnityEngine.Object.FindFirstObjectByType<HUBRankedController>(UnityEngine.FindObjectsInactive.Include);
                            if (hrc is not null)
                            {
                                overlay = HarmonyLib.AccessTools.Field(typeof(HUBRankedController), "matchmakingOverlay")?.GetValue(hrc) as IMatchmakingOverlay;
                            }
                        }
                        catch
                        {
                            // overlay is optional
                        }

                        var errorContext = new NetworkMatchController.MatchmakeErrorContext { GameMode = mode };

                        void OnMatchCreated(PlayerDetails[] players)
                        {
                            try
                            {
                                NetworkMatchController.StartVersusScene(players);
                            }
                            catch (Exception ex)
                            {
                                Metadata.Log.Error($"StartVersusScene failed: {ex.Message}");
                            }
                        }

                        void OnJoinError(NetworkMatchController.MatchmakeErrorContext ctx, SharedLogicUtils.DataTypes.ErrorResponse err)
                        {
                            Metadata.Log.Error($"Matchmaking error: {err}");
                            tcs.TrySetResult(new { ok = false, error = $"Matchmaking failed: {err?.ToString() ?? ctx.GameMode.ToString()}" });
                        }

                        TPCI.Coroutines.YieldCommandDelegate? returnPostMatchCallback = null;
                        if (GameManager.instance is not null)
                        {
                            returnPostMatchCallback = GameManager.instance.LoadMainSceneAsync;
                        }

                        NetworkMatchController.JoinMatchMaking(
                            userDeck,
                            gameplayType,
                            mode,
                            string.Empty,
                            OnMatchCreated,
                            errorContext,
                            overlay,
                            OnJoinError,
                            returnPostMatchCallback);

                        if (hrc is not null)
                        {
                            try
                            {
                                HarmonyLib.AccessTools.Method(typeof(HUBRankedController), "ShowMatchmakingOverlay")
                                    ?.Invoke(hrc, new object[] { gameplayType, mode, userDeck });
                            }
                            catch (Exception ex)
                            {
                                Metadata.Log.Error($"ShowMatchmakingOverlay failed: {ex.Message}");
                            }
                        }

                        tcs.TrySetResult(new
                        {
                            ok = true,
                            queued = true,
                            inMatchQueue = NetworkMatchController.inMatchQueue,
                            deckId = userDeck.id,
                            deckName = userDeck.deckName,
                            gameMode = mode.ToString(),
                            gameplayType = gameplayType.ToString(),
                            message = "Queued for match; call ptcg_live_wait_for_turn to wait for match start."
                        });
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(new { ok = false, error = ex.Message });
                    }
                });
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new { ok = false, error = ex.Message });
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(8)))
        {
            return new { ok = false, error = "Timed out waiting to enter matchmaking queue." };
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    private static object SerializeDeck(
        PlayerInventoryManager inv,
        DeckInfo d,
        string? activeStandardId,
        string? activeExpandedId,
        bool includeCards,
        bool runValidation)
    {
        if (includeCards)
        {
            if (runValidation)
            {
                var validation = DeckMutationController.ValidateAndCheckOwnership(inv, d, mutateDeck: false);
                return new
                {
                    id = d.id,
                    name = d.deckName,
                    size = d.size,
                    validStandard = d.valid,
                    validExpanded = d.validExpanded,
                    starred = d.starred ? (bool?)true : null,
                    isActiveStandard = d.id == activeStandardId ? (bool?)true : null,
                    isActiveExpanded = d.id == activeExpandedId ? (bool?)true : null,
                    playableModes = validation.playableModes,
                    missingCards = validation.missingCards.Count > 0 ? validation.missingCards : null,
                    cards = d.cards,
                    deckText = SafeExportDeckText(d)
                };
            }

            return new
            {
                id = d.id,
                name = d.deckName,
                size = d.size,
                validStandard = d.valid,
                validExpanded = d.validExpanded,
                starred = d.starred ? (bool?)true : null,
                isActiveStandard = d.id == activeStandardId ? (bool?)true : null,
                isActiveExpanded = d.id == activeExpandedId ? (bool?)true : null,
                cards = d.cards,
                deckText = SafeExportDeckText(d)
            };
        }

        var previewCards = GetPreviewCardNames(d, 2);
        return new
        {
            id = d.id,
            name = d.deckName,
            size = d.size,
            validStandard = d.valid,
            validExpanded = d.validExpanded,
            starred = d.starred ? (bool?)true : null,
            isActiveStandard = d.id == activeStandardId ? (bool?)true : null,
            previewCards = previewCards.Count > 0 ? previewCards : null
        };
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
