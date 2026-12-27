using System.Reflection;
using HarmonyLib;
using Quaxly.McpBridge.Match.Lifecycle;

namespace Quaxly.McpBridge.Match.Selection;

internal static class SelectionTracker
{
    private static readonly object Sync = new();
    private static InputRequestOperation? _current;
    private static object? _activeMulliganController;
    private static int _mulliganSeq;
    private static FieldInfo? _mulliganModeField;
    private static MethodInfo? _mulliganCloseMethod;
    private static FieldInfo? _mmMulliganOverlayField;
    private static FieldInfo? _mmOverlayContainerField;

    public static InputRequestOperation? Current
    {
        get
        {
            lock (Sync)
            {
                if (_current is not null &&
                    (!GameReflect.IsCurrentlyRequesting(_current) || GameReflect.GetSelectionRequest(_current) is null))
                {
                    return null;
                }
                return _current;
            }
        }
    }

    public static string MulliganSelectionId =>
        $"mulligan-confirm-{Volatile.Read(ref _mulliganSeq)}-{ActiveMulliganMode}";

    public static string ActiveMulliganMode
    {
        get
        {
            lock (Sync)
            {
                if (_activeMulliganController is not null && _mulliganModeField is not null)
                {
                    var m = _mulliganModeField.GetValue(_activeMulliganController)?.ToString();
                    if (!string.IsNullOrWhiteSpace(m) && m != "NONE")
                    {
                        return m;
                    }
                }
                return "OPPONENT";
            }
        }
    }

    public static bool IsMulliganOpen
    {
        get
        {
            lock (Sync)
            {
                if (_activeMulliganController is not null && _mulliganModeField is not null)
                {
                    var mode = _mulliganModeField.GetValue(_activeMulliganController)?.ToString();
                    if (!string.IsNullOrWhiteSpace(mode) && mode != "NONE")
                    {
                        return true;
                    }
                }
            }

            try
            {
                var mm = ClientContext.SafeGetMatchManager();
                if (mm is not null && _mmMulliganOverlayField?.GetValue(mm) is MulliganDisplayOverlay overlay)
                {
                    return overlay.isOpen;
                }
            }
            catch
            {
                // ignore
            }

            return false;
        }
    }

    public static void ApplyPatches(Harmony harmony)
    {
        var opType = typeof(InputRequestOperation);

        var runMethod = AccessTools.Method(opType, "RunOperation");
        var onFinishedMethod = AccessTools.Method(opType, "OnFinished");
        var forceCompleteMethod = AccessTools.Method(opType, "ForceCompleteOperation");

        if (runMethod is not null)
        {
            harmony.Patch(runMethod, prefix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnRunOperationPrefix)));
        }
        if (onFinishedMethod is not null)
        {
            harmony.Patch(onFinishedMethod, postfix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnSelectionCompletedPostfix)));
        }
        if (forceCompleteMethod is not null)
        {
            harmony.Patch(forceCompleteMethod, postfix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnSelectionCompletedPostfix)));
        }

        // MulliganController patches
        var mcType = typeof(MulliganController);
        _mulliganModeField = AccessTools.Field(mcType, "currentMode");
        _mulliganCloseMethod = AccessTools.Method(mcType, "OnMulligansClose");
        _mmMulliganOverlayField = AccessTools.Field(typeof(MatchManager), "mulliganOverlay");
        _mmOverlayContainerField = AccessTools.Field(typeof(MatchManager), "inSceneOverlayContainer");

        foreach (var m in AccessTools.GetDeclaredMethods(mcType))
        {
            if (m.Name == "ShowMulligans")
            {
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnShowMulligansPrefix)));
            }
        }
        if (_mulliganCloseMethod is not null)
        {
            harmony.Patch(_mulliganCloseMethod, postfix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnMulligansClosedPostfix)));
        }
        var mcReset = AccessTools.Method(mcType, "Reset");
        if (mcReset is not null)
        {
            harmony.Patch(mcReset, postfix: new HarmonyMethod(typeof(SelectionTracker), nameof(OnMulligansClosedPostfix)));
        }

        Metadata.Log.Info("SelectionTracker Harmony patches applied.");
    }

    private static void OnRunOperationPrefix(InputRequestOperation __instance)
    {
        lock (Sync)
        {
            _current = __instance;
        }
    }

    private static void OnSelectionCompletedPostfix(InputRequestOperation __instance)
    {
        lock (Sync)
        {
            if (ReferenceEquals(_current, __instance))
            {
                _current = null;
            }
        }
    }

    private static void OnShowMulligansPrefix(object __instance)
    {
        Interlocked.Increment(ref _mulliganSeq);
        lock (Sync)
        {
            _activeMulliganController = __instance;
        }
    }

    private static void OnMulligansClosedPostfix()
    {
        lock (Sync)
        {
            _activeMulliganController = null;
        }
    }

    public static void ClearMulligan()
    {
        lock (Sync)
        {
            _activeMulliganController = null;
        }
    }

    public static void CloseMulliganIfOpen()
    {
        try
        {
            var mm = ClientContext.SafeGetMatchManager();
            if (mm is not null)
            {
                if (_mmOverlayContainerField?.GetValue(mm) is ModalDrawerBuilder drawer)
                {
                    drawer.CloseDrawer();
                }
                if (_mmMulliganOverlayField?.GetValue(mm) is MulliganDisplayOverlay overlay && overlay.isOpen)
                {
                    overlay.Close();
                }
            }

            object? controller;
            string? mode;
            lock (Sync)
            {
                controller = _activeMulliganController;
                mode = controller is not null && _mulliganModeField is not null
                    ? _mulliganModeField.GetValue(controller)?.ToString()
                    : null;
            }

            if (controller is not null && !string.IsNullOrWhiteSpace(mode) && mode != "NONE")
            {
                _mulliganCloseMethod?.Invoke(controller, null);
            }
        }
        finally
        {
            ClearMulligan();
        }
    }

    public static void ClearIfMatches(InputRequestOperation op)
    {
        lock (Sync)
        {
            if (ReferenceEquals(_current, op))
            {
                _current = null;
            }
        }
    }
}
