using MatchLogic;
using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Decks;
using Quaxly.McpBridge.Match.Actions;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Match.Lifecycle;

internal static class MatchLauncher
{
    private sealed class LaunchResult
    {
        public bool ok { get; set; }
        public bool? started { get; set; }
        public bool? pending { get; set; }
        public bool? queued { get; set; }
        public bool? inMatchQueue { get; set; }
        public string? deckId { get; set; }
        public string? deckName { get; set; }
        public string? gameMode { get; set; }
        public string? gameplayType { get; set; }
        public string? message { get; set; }
    }

    private static bool TryResolveLobbyAndDeck(
        GameMode mode,
        string? deckId,
        string? deckName,
        string notFoundError,
        bool checkQueue,
        out PlayerInventoryManager? inv,
        out Dictionary<string, DeckInfo> decks,
        out DeckInfo? userDeck,
        out ApiResult? errorResult)
    {
        inv = null;
        decks = new Dictionary<string, DeckInfo>();
        userDeck = null;

        if (ClientContext.SafeGetMatchManager()?.currentMatch is not null)
        {
            errorResult = ApiResult.Fail("Already in an active match.");
            return false;
        }

        if (checkQueue && NetworkMatchController.inMatchQueue)
        {
            errorResult = ApiResult.Fail("Already in matchmaking queue.");
            return false;
        }

        if (!ClientContext.IsLobbyReady())
        {
            errorResult = ApiResult.Fail($"Client lobby is not ready yet (scene={ClientContext.GetActiveSceneName()}). Wait until GET /health reports inLobby=true.");
            return false;
        }

        inv = PlayerInventoryManager.instance;
        if (inv is null)
        {
            errorResult = ApiResult.Fail("PlayerInventoryManager is not available.");
            return false;
        }

        var rawDecks = new Dictionary<string, DeckInfo>();
        inv.GetCachedDecks(ref rawDecks);
        decks = rawDecks ?? new Dictionary<string, DeckInfo>();

        if (!string.IsNullOrWhiteSpace(deckId) || !string.IsNullOrWhiteSpace(deckName))
        {
            if (!DeckHelpers.TryFindDeck(decks, deckId, deckName, out userDeck, allowSubstringFallback: true) || userDeck is null)
            {
                errorResult = ApiResult.Fail(notFoundError);
                return false;
            }
        }
        else if (!inv.TryGetActiveDeck(mode, out userDeck) || userDeck is null)
        {
            errorResult = ApiResult.Fail($"No active deck set for {mode}, and no deckId/deckName was provided.");
            return false;
        }

        errorResult = null;
        return true;
    }

    public static object StartTestDeck(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return ApiResult.Fail("UnityMainThreadDispatcher is not initialized.");
        }

        JObject json;
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
        }
        catch (Exception ex)
        {
            return ApiResult.Fail($"Invalid JSON: {ex.Message}");
        }

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var aiDeckId = json.Value<string>("aiDeckId");
        var aiDeckName = json.Value<string>("aiDeckName");
        var enableTimers = json.Value<bool?>("enableTimers") ?? false;
        var mode = DeckHelpers.ParseGameMode(json.Value<string>("gameMode"));

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? resolvedDeckId = null;

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                if (!TryResolveLobbyAndDeck(mode, deckId, deckName, "Requested user deck not found.", checkQueue: false,
                        out _, out var decks, out var userDeck, out var errorResult) || userDeck is null)
                {
                    tcs.TrySetResult(errorResult!);
                    return;
                }

                resolvedDeckId = userDeck.id;

                if (!string.IsNullOrWhiteSpace(aiDeckId) || !string.IsNullOrWhiteSpace(aiDeckName))
                {
                    if (!DeckHelpers.TryFindDeck(decks, aiDeckId, aiDeckName, out var aiDeck, allowSubstringFallback: true) || aiDeck is null)
                    {
                        tcs.TrySetResult(ApiResult.Fail("Requested AI deck not found."));
                        return;
                    }
                    OfflineMatchInitiator.SetAISettings(aiDeck);
                }

                void OnDeckInvalid()
                {
                    try { RainierManager.instance?.popupBlocker?.Hide(); } catch { }
                    tcs.TrySetResult(ApiResult.Fail($"Deck '{userDeck.deckName}' is invalid for {mode}."));
                }

                void OnMatchCreated(PlayerDetails[] players)
                {
                    try
                    {
                        OfflineMatchInitiator.BeginTransitionToOfflineMatchScene(false);
                        tcs.TrySetResult(new LaunchResult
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
                        tcs.TrySetResult(ApiResult.Fail($"Match created but scene transition failed: {ex.Message}"));
                    }
                }

                void OnJoinError(NetworkMatchController.MatchmakeErrorContext ctx, SharedLogicUtils.DataTypes.ErrorResponse err)
                {
                    try { RainierManager.instance?.popupBlocker?.Hide(); } catch { }
                    tcs.TrySetResult(ApiResult.Fail($"Failed to start Test Deck: {err?.ToString() ?? ctx.ToString()}"));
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
                tcs.TrySetResult(ApiResult.Fail(ex.Message));
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(10)))
        {
            return new LaunchResult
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
            return ApiResult.Fail("UnityMainThreadDispatcher is not initialized.");
        }

        JObject json;
        try
        {
            json = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
        }
        catch (Exception ex)
        {
            return ApiResult.Fail($"Invalid JSON: {ex.Message}");
        }

        var deckId = json.Value<string>("deckId");
        var deckName = json.Value<string>("deckName");
        var mode = DeckHelpers.ParseGameMode(json.Value<string>("gameMode"));
        var gameplayTypeStr = json.Value<string>("gameplayType");
        var gameplayType = GameplayType.Ranked;
        if (!string.IsNullOrWhiteSpace(gameplayTypeStr))
        {
            if (!Enum.TryParse<GameplayType>(gameplayTypeStr, true, out var parsedGt) ||
                (parsedGt != GameplayType.Ranked && parsedGt != GameplayType.Casual))
            {
                return ApiResult.Fail($"Invalid gameplayType '{gameplayTypeStr}'. Supported: Ranked, Casual.");
            }
            gameplayType = parsedGt;
        }

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                if (!TryResolveLobbyAndDeck(mode, deckId, deckName, "Requested deck not found.", checkQueue: true,
                        out var inv, out _, out var userDeck, out var errorResult) || inv is null || userDeck is null)
                {
                    tcs.TrySetResult(errorResult!);
                    return;
                }

                if (gameplayType == GameplayType.Ranked && mode != GameMode.Standard)
                {
                    tcs.TrySetResult(ApiResult.Fail("Ranked matchmaking only supports Standard format."));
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
                        tcs.TrySetResult(ApiResult.Fail($"Deck '{userDeck.deckName}' contains unowned cards and cannot enter {gameplayType} ({mode}), though it is playable in Test Deck and Friend Match."));
                        return;
                    }
                    tcs.TrySetResult(ApiResult.Fail($"Deck '{userDeck.deckName}' is not valid for {mode}."));
                    return;
                }

                inv.SetActiveDeck(mode, userDeck.id, success =>
                {
                    try
                    {
                        if (!success)
                        {
                            tcs.TrySetResult(ApiResult.Fail($"SetActiveDeck failed for '{userDeck.deckName}'."));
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
                            tcs.TrySetResult(ApiResult.Fail($"Matchmaking failed: {err?.ToString() ?? ctx.GameMode.ToString()}"));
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

                        tcs.TrySetResult(new LaunchResult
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
                        tcs.TrySetResult(ApiResult.Fail(ex.Message));
                    }
                });
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(ApiResult.Fail(ex.Message));
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(8)))
        {
            return ApiResult.Fail("Timed out waiting to enter matchmaking queue.");
        }

        return tcs.Task.GetAwaiter().GetResult();
    }
}
