using System.Collections;
using System.Diagnostics;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Quaxly.McpBridge.Match.Lifecycle;

internal static class ReturnToLobbyController
{
    private sealed class ReturnToLobbyResult
    {
        public bool ok { get; set; }
        public bool returnedToLobby { get; set; }
        public bool? timedOut { get; set; }
        public bool? inLobby { get; set; }
        public bool? alreadyInLobby { get; set; }
        public string? sceneName { get; set; }
        public int? dismissedRewards { get; set; }
        public bool? continuedResultsOverlay { get; set; }
        public string? error { get; set; }

        public static ReturnToLobbyResult Fail(string error) => new()
        {
            ok = false,
            returnedToLobby = false,
            error = error
        };
    }

    private static int _activeRunId;
    private static int _nextRunId;

    public static object ReturnToLobby(string body)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return ReturnToLobbyResult.Fail("UnityMainThreadDispatcher is not initialized.");
        }

        int runId = Interlocked.Increment(ref _nextRunId);
        if (runId <= 0) runId = 1;
        if (Interlocked.CompareExchange(ref _activeRunId, runId, 0) != 0)
        {
            return ReturnToLobbyResult.Fail("Return-to-lobby is already in progress.");
        }

        int timeoutMs = 25000;
        bool force = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                var json = JObject.Parse(body);
                if (json["timeoutMs"] is { Type: not JTokenType.Null } timeoutTok)
                {
                    timeoutMs = Math.Clamp(timeoutTok.Value<int>(), 3000, 60000);
                }
                if (json["force"] is { Type: not JTokenType.Null } forceTok)
                {
                    force = forceTok.Value<bool>();
                }
            }
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _activeRunId, 0, runId);
            return ReturnToLobbyResult.Fail($"Invalid JSON: {ex.Message}");
        }

        var cancelled = new bool[1];
        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            UnityMainThreadDispatcher.Instance().Enqueue(() =>
            {
                try
                {
                    UnityMainThreadDispatcher.Instance().StartCoroutine(
                        ReturnToLobbyRoutine(runId, cancelled, timeoutMs, force, tcs));
                }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref _activeRunId, 0, runId);
                    tcs.TrySetResult(ReturnToLobbyResult.Fail(ex.Message));
                }
            });
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _activeRunId, 0, runId);
            return ReturnToLobbyResult.Fail(ex.Message);
        }

        if (!tcs.Task.Wait(TimeSpan.FromMilliseconds(timeoutMs + 3000)))
        {
            Volatile.Write(ref cancelled[0], true);
            Interlocked.CompareExchange(ref _activeRunId, 0, runId);
            return new ReturnToLobbyResult
            {
                ok = false,
                returnedToLobby = false,
                timedOut = true,
                error = "Timed out waiting for client to return to lobby."
            };
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    private static IEnumerator ReturnToLobbyRoutine(
        int runId,
        bool[] cancelled,
        int timeoutMs,
        bool force,
        TaskCompletionSource<object> tcs)
    {
        void Finish(object payload)
        {
            Interlocked.CompareExchange(ref _activeRunId, 0, runId);
            tcs.TrySetResult(payload);
        }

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
        long? lastContinueAttemptMs = null;

        try
        {
            var mm = ClientContext.SafeGetMatchManager();
            var match = mm?.currentMatch;
            var board = GameReflect.GetBoardState(match);
            var initialOverlay = UnityEngine.Object.FindFirstObjectByType<MatchResultsScreenOverlay>();

            if (match is not null)
            {
                bool isGameOver = match.gameOver || (board?.isGameOver == true);
                if (!isGameOver && initialOverlay is null && !force)
                {
                    Finish(ReturnToLobbyResult.Fail("Match is still in progress (gameOver is false). Finish or concede first, or pass force=true."));
                    yield break;
                }
            }
        }
        catch (Exception ex)
        {
            Finish(ReturnToLobbyResult.Fail(ex.Message));
            yield break;
        }

        while (sw.ElapsedMilliseconds < timeoutMs && !Volatile.Read(ref cancelled[0]))
        {
            bool closedReward = false;
            bool finishNow = false;
            ReturnToLobbyResult? finishPayload = null;
            string? fatalError = null;

            try
            {
                if (ClientContext.IsLobbyReady())
                {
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
                            finishPayload = new ReturnToLobbyResult
                            {
                                ok = true,
                                returnedToLobby = true,
                                inLobby = true,
                                alreadyInLobby = firstTick && dismissedRewards == 0,
                                sceneName = ClientContext.GetActiveSceneName(),
                                dismissedRewards = dismissedRewards,
                                continuedResultsOverlay = continuedResultsOverlay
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
                            bool canRetryContinue = !lastContinueAttemptMs.HasValue ||
                                                    sw.ElapsedMilliseconds - lastContinueAttemptMs.Value >= 3000;
                            if (sw.ElapsedMilliseconds - firstOverlaySeenMs.Value >= 600 &&
                                (!continuedResultsOverlay || canRetryContinue))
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
                                lastContinueAttemptMs = sw.ElapsedMilliseconds;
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
                Finish(ReturnToLobbyResult.Fail(fatalError));
                yield break;
            }

            if (finishNow && finishPayload is not null)
            {
                Finish(finishPayload);
                yield break;
            }

            firstTick = false;
            yield return new UnityEngine.WaitForSeconds(closedReward ? 0.5f : 0.25f);
        }

        Finish(new ReturnToLobbyResult
        {
            ok = false,
            returnedToLobby = false,
            timedOut = true,
            inLobby = ClientContext.IsLobbyReady(),
            sceneName = ClientContext.GetActiveSceneName(),
            dismissedRewards = dismissedRewards,
            continuedResultsOverlay = continuedResultsOverlay
        });
    }
}
