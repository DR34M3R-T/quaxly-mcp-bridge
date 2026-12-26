using System.Collections;
using System.Diagnostics;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Quaxly.McpBridge;

internal static class ReturnToLobbyController
{
    private static int _inProgress;

    public static object ReturnToLobby(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return new { ok = false, returnedToLobby = false, error = "UnityMainThreadDispatcher is not initialized." };
        }

        if (Interlocked.CompareExchange(ref _inProgress, 1, 0) != 0)
        {
            return new { ok = false, returnedToLobby = false, error = "Return-to-lobby is already in progress." };
        }

        int timeoutMs = 25000;
        bool force = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                var json = JObject.Parse(body);
                if (json["timeoutMs"] is not null)
                {
                    timeoutMs = Math.Clamp(json.Value<int>("timeoutMs"), 3000, 60000);
                }
                if (json["force"] is not null)
                {
                    force = json.Value<bool>("force");
                }
            }
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _inProgress, 0);
            return new { ok = false, returnedToLobby = false, error = $"Invalid JSON: {ex.Message}" };
        }

        try
        {
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            UnityMainThreadDispatcher.Instance().Enqueue(() =>
            {
                try
                {
                    UnityMainThreadDispatcher.Instance().StartCoroutine(ReturnToLobbyRoutine(timeoutMs, force, tcs));
                }
                catch (Exception ex)
                {
                    Interlocked.Exchange(ref _inProgress, 0);
                    tcs.TrySetResult(new { ok = false, returnedToLobby = false, error = ex.Message });
                }
            });

            if (!tcs.Task.Wait(TimeSpan.FromMilliseconds(timeoutMs + 3000)))
            {
                Interlocked.Exchange(ref _inProgress, 0);
                return new
                {
                    ok = false,
                    returnedToLobby = false,
                    timedOut = true,
                    error = "Timed out waiting for client to return to lobby."
                };
            }

            return tcs.Task.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _inProgress, 0);
            return new { ok = false, returnedToLobby = false, error = ex.Message };
        }
        finally
        {
            Interlocked.Exchange(ref _inProgress, 0);
        }
    }

    private static IEnumerator ReturnToLobbyRoutine(int timeoutMs, bool force, TaskCompletionSource<object> tcs)
    {
        var showingField = AccessTools.Field(typeof(MatchResultsScreenOverlay), "showing");
        var beganField = AccessTools.Field(typeof(MatchResultsScreenOverlay), "beganTransitionToMainMenu");
        var callbackField = AccessTools.Field(typeof(MatchResultsScreenOverlay), "_returnPostMatchCallback");
        var setButtonTappedMethod = AccessTools.Method(typeof(MatchResultsScreenOverlay), "SetButtonTappedFlag");
        var continueMethod = AccessTools.Method(typeof(MatchResultsScreenOverlay), "Continue");

        var sw = Stopwatch.StartNew();
        bool firstTick = true;
        int cleanLobbyTicks = 0;
        int dismissedRewards = 0;
        bool continuedResultsOverlay = false;
        long? firstOverlaySeenMs = null;

        // Initial safety check (must run outside try/catch around yield).
        try
        {
            var mm = BoardSerializer.SafeGetMatchManager();
            var match = mm?.currentMatch;
            var board = GameReflect.GetBoardState(match);
            var initialOverlay = UnityEngine.Object.FindFirstObjectByType<MatchResultsScreenOverlay>();

            if (match is not null)
            {
                bool isGameOver = match.gameOver || (board?.isGameOver == true);
                if (!isGameOver && initialOverlay is null && !force)
                {
                    tcs.TrySetResult(new
                    {
                        ok = false,
                        returnedToLobby = false,
                        error = "Match is still in progress (gameOver is false). Finish or concede first, or pass force=true."
                    });
                    Interlocked.Exchange(ref _inProgress, 0);
                    yield break;
                }
            }
        }
        catch (Exception ex)
        {
            tcs.TrySetResult(new { ok = false, returnedToLobby = false, error = ex.Message });
            Interlocked.Exchange(ref _inProgress, 0);
            yield break;
        }

        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            bool lobbyReady = false;
            bool closedReward = false;
            bool finishNow = false;
            object? finishPayload = null;
            string? fatalError = null;

            try
            {
                if (BoardSerializer.IsLobbyReady())
                {
                    lobbyReady = true;
                    var roc = UnityEngine.Object.FindFirstObjectByType<RewardOverlaysController>();
                    if (roc is not null && roc.activeOverlay is not null)
                    {
                        try
                        {
                            roc.CloseScreen(true);
                            dismissedRewards++;
                            Metadata.Log.Info($"ReturnToLobby: closed RewardOverlaysController (count={dismissedRewards}).");
                        }
                        catch (Exception ex)
                        {
                            Metadata.Log.Error($"ReturnToLobby: CloseScreen failed: {ex.Message}");
                        }
                        cleanLobbyTicks = 0;
                        closedReward = true;
                    }
                    else
                    {
                        cleanLobbyTicks++;
                        if (cleanLobbyTicks >= 2 || (firstTick && dismissedRewards == 0))
                        {
                            finishNow = true;
                            finishPayload = new
                            {
                                ok = true,
                                returnedToLobby = true,
                                inLobby = true,
                                alreadyInLobby = firstTick && dismissedRewards == 0,
                                sceneName = BoardSerializer.GetActiveSceneName(),
                                dismissedRewards,
                                continuedResultsOverlay
                            };
                        }
                    }
                }
                else
                {
                    cleanLobbyTicks = 0;
                    var overlay = UnityEngine.Object.FindFirstObjectByType<MatchResultsScreenOverlay>();
                    if (overlay is not null)
                    {
                        bool showing = (bool)(showingField?.GetValue(overlay) ?? false);
                        bool began = (bool)(beganField?.GetValue(overlay) ?? false);
                        if (showing && !began)
                        {
                            try
                            {
                                setButtonTappedMethod?.Invoke(overlay, null);
                            }
                            catch (Exception ex)
                            {
                                Metadata.Log.Error($"ReturnToLobby: SetButtonTappedFlag failed: {ex.Message}");
                            }

                            firstOverlaySeenMs ??= sw.ElapsedMilliseconds;
                            if (sw.ElapsedMilliseconds - firstOverlaySeenMs.Value >= 600)
                            {
                                if (callbackField is not null &&
                                    callbackField.GetValue(overlay) is null &&
                                    GameManager.instance is not null)
                                {
                                    TPCI.Coroutines.YieldCommandDelegate cb = GameManager.instance.LoadMainSceneAsync;
                                    callbackField.SetValue(overlay, cb);
                                }

                                continueMethod?.Invoke(overlay, null);
                                continuedResultsOverlay = true;
                                Metadata.Log.Info("ReturnToLobby: invoked MatchResultsScreenOverlay.Continue().");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                fatalError = ex.Message;
            }

            if (fatalError is not null)
            {
                tcs.TrySetResult(new { ok = false, returnedToLobby = false, error = fatalError });
                Interlocked.Exchange(ref _inProgress, 0);
                yield break;
            }

            if (finishNow && finishPayload is not null)
            {
                tcs.TrySetResult(finishPayload);
                Interlocked.Exchange(ref _inProgress, 0);
                yield break;
            }

            firstTick = false;
            if (closedReward)
            {
                yield return new UnityEngine.WaitForSeconds(0.5f);
            }
            else if (lobbyReady)
            {
                yield return new UnityEngine.WaitForSeconds(0.25f);
            }
            else
            {
                yield return new UnityEngine.WaitForSeconds(0.25f);
            }
        }

        tcs.TrySetResult(new
        {
            ok = true,
            returnedToLobby = false,
            timedOut = true,
            inLobby = BoardSerializer.IsLobbyReady(),
            sceneName = BoardSerializer.GetActiveSceneName(),
            dismissedRewards,
            continuedResultsOverlay
        });
        Interlocked.Exchange(ref _inProgress, 0);
    }
}
