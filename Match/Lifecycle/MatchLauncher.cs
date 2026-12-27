using MatchLogic;
using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Decks;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Match.Lifecycle;

internal static class MatchLauncher
{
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
        var mode = DeckController.ParseGameMode(json.Value<string>("gameMode"));

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? resolvedDeckId = null;

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                if (ClientContext.SafeGetMatchManager()?.currentMatch is not null)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in an active match." });
                    return;
                }

                if (!ClientContext.IsLobbyReady())
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        error = $"Client lobby is not ready yet (scene={ClientContext.GetActiveSceneName()}). Wait until GET /health reports inLobby=true."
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
                    if (!DeckController.TryFindDeck(decks, deckId, deckName, out userDeck) || userDeck is null)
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
                    if (!DeckController.TryFindDeck(decks, aiDeckId, aiDeckName, out var aiDeck) || aiDeck is null)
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
        var mode = DeckController.ParseGameMode(json.Value<string>("gameMode"));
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
                if (ClientContext.SafeGetMatchManager()?.currentMatch is not null)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in an active match." });
                    return;
                }

                if (NetworkMatchController.inMatchQueue)
                {
                    tcs.TrySetResult(new { ok = false, error = "Already in matchmaking queue." });
                    return;
                }

                if (!ClientContext.IsLobbyReady())
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        error = $"Client lobby is not ready yet (scene={ClientContext.GetActiveSceneName()}). Wait until GET /health reports inLobby=true."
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
                    if (!DeckController.TryFindDeck(decks, deckId, deckName, out userDeck) || userDeck is null)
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
}
