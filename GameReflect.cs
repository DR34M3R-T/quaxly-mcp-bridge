using System.Reflection;
using HarmonyLib;
using MatchLogic;
using RainierClientSDK;

namespace Quaxly.McpBridge;

internal static class GameReflect
{
    private static readonly PropertyInfo? BoardStateProp =
        AccessTools.Property(typeof(MatchInfo), "boardState");

    private static readonly FieldInfo? SelectionRequestField =
        AccessTools.Field(typeof(InputRequestOperation), "selectionRequest");

    private static readonly FieldInfo? CurrentlyRequestingField =
        AccessTools.Field(typeof(InputRequestOperation), "currentlyRequesting");

    private static readonly FieldInfo? AssociatedMenuField =
        AccessTools.Field(typeof(InputRequestOperation), "associatedSelectionMenu");

    private static readonly FieldInfo? OperationField =
        AccessTools.Field(typeof(InputRequestOperation), "operation");

    private static readonly MethodInfo? OnFinishedMethod =
        AccessTools.Method(typeof(InputRequestOperation), "OnFinished", new[] { typeof(PlayerSelection) });

    private static readonly PropertyInfo? MaxTargetsProp =
        AccessTools.Property(typeof(ReparentSelection), "maxTargets");

    private static readonly PropertyInfo? MinTargetsProp =
        AccessTools.Property(typeof(ReparentSelection), "minTargets");

    public static MatchBoard? GetBoardState(MatchInfo? match) =>
        match is null ? null : BoardStateProp?.GetValue(match) as MatchBoard;

    public static PlayerSelection? GetSelectionRequest(InputRequestOperation? op) =>
        op is null ? null : SelectionRequestField?.GetValue(op) as PlayerSelection;

    public static bool IsCurrentlyRequesting(InputRequestOperation? op) =>
        op is not null && CurrentlyRequestingField?.GetValue(op) is bool b && b;

    public static ISelectionRequestHandler? GetAssociatedMenu(InputRequestOperation? op) =>
        op is null ? null : AssociatedMenuField?.GetValue(op) as ISelectionRequestHandler;

    public static MatchOperationResult? GetOperation(InputRequestOperation? op) =>
        op is null ? null : OperationField?.GetValue(op) as MatchOperationResult;

    public static void InvokeOnFinished(InputRequestOperation op, PlayerSelection answered)
    {
        if (OnFinishedMethod is null)
        {
            throw new MissingMethodException("InputRequestOperation", "OnFinished");
        }
        OnFinishedMethod.Invoke(op, new object[] { answered });
    }

    public static int GetIntProp(object obj, string name, int fallback = 0)
    {
        var p = AccessTools.Property(obj.GetType(), name);
        return p?.GetValue(obj) is int v ? v : fallback;
    }

    private static readonly FieldInfo? MatchAccountIdField =
        AccessTools.Field(typeof(MatchInfo), "accountID");

    private static readonly FieldInfo? EndTurnPressedField =
        AccessTools.Field(typeof(MatchManager), "endTurnPressed");

    private static readonly FieldInfo? ShowingSetupBannerField =
        AccessTools.Field(typeof(MatchManager), "showingSetupBanner");

    private static readonly PropertyInfo? WaitingForReadyProp =
        AccessTools.Property(typeof(MatchManager), "_waitingForReady");

    public static bool IsEndTurnPressed(MatchManager? mm) =>
        mm is not null && EndTurnPressedField?.GetValue(mm) is bool b && b;

    public static bool IsShowingSetupBanner(MatchManager? mm) =>
        mm is not null && ShowingSetupBannerField?.GetValue(mm) is bool b && b;

    public static bool IsWaitingForReady(MatchManager? mm) =>
        mm is not null && WaitingForReadyProp?.GetValue(mm) is bool b && b;

    public static string GetMatchAccountId(MatchInfo? match) =>
        match is null ? string.Empty : MatchAccountIdField?.GetValue(match) as string ?? string.Empty;

    public static string GetAccountId(PlayerInfo? info)
    {
        if (info?.details is null) return string.Empty;
        var d = info.details;
        var p = AccessTools.Property(d.GetType(), "accountID")
            ?? AccessTools.Property(d.GetType(), "playerAccountID");
        if (p?.GetValue(d) is string ps) return ps;
        var f = AccessTools.Field(d.GetType(), "accountID")
            ?? AccessTools.Field(d.GetType(), "playerAccountID");
        return f?.GetValue(d) as string ?? string.Empty;
    }
}
