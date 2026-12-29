using System.Reflection;
using HarmonyLib;
using MatchLogic;
using Quaxly.McpBridge.Match.Actions;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.State;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.Selection;

internal static class SelectionExecutor
{
    public static ApiResult ExecuteSelection(ActionRequest req, string matchId)
    {
        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        if (activeOp is null || activeSelection is null)
        {
            if (SelectionTracker.IsMulliganOpen)
            {
                SelectionTracker.CloseMulliganIfOpen();
                return ApiResult.Ok("Selection resolved (MulliganConfirm)");
            }
            return ApiResult.Fail("No active selection prompt right now.");
        }

        var answered = activeSelection.CopySelection();

        if (req.auto == true)
        {
            answered.HandleTimeOutAutoSelection();
        }
        else
        {
            switch (answered.variableSelection)
            {
                case TextSelection ts:
                    if (!req.selectedIndex.HasValue || req.selectedIndex.Value < 0 || req.selectedIndex.Value >= ts.options.Count)
                        return ApiResult.Fail($"Invalid selectedIndex for TextSelection (0..{ts.options.Count - 1})");
                    ts.selectedIndex = req.selectedIndex.Value;
                    break;

                case ActionSelection act:
                    if (!req.selectedIndex.HasValue || req.selectedIndex.Value < 0 || req.selectedIndex.Value >= act.options.Count)
                        return ApiResult.Fail($"Invalid selectedIndex for ActionSelection (0..{act.options.Count - 1})");
                    act.selectedIndex = req.selectedIndex.Value;
                    break;

                case EntitySelection es:
                    foreach (var group in es.selectionGroups)
                    {
                        group.selectedOptions.Clear();
                    }

                    if (req.groupSelections is { Count: > 0 })
                    {
                        foreach (var gs in req.groupSelections)
                        {
                            if (gs.groupIndex < 0 || gs.groupIndex >= es.selectionGroups.Count)
                            {
                                return ApiResult.Fail($"Invalid groupIndex: {gs.groupIndex}");
                            }
                            var group = es.selectionGroups[gs.groupIndex];
                            foreach (var rawId in gs.entityIds ?? new List<string>())
                            {
                                var id = ShortIdRegistry.ResolveEntityId(rawId) ?? rawId;
                                var opt = group.validOptions.FirstOrDefault(o =>
                                    string.Equals(o.entityID, id, StringComparison.Ordinal) &&
                                    !group.selectedOptions.Contains(o.cardAddress));
                                if (opt is null || group.selectedOptions.Count >= group.maxAmount)
                                {
                                    return ApiResult.Fail($"entityId {id} is not valid or exceeds limit in group {gs.groupIndex}");
                                }
                                group.selectedOptions.Add(opt.cardAddress);
                            }
                        }
                    }
                    else
                    {
                        foreach (var rawId in req.entityIds ?? new List<string>())
                        {
                            var id = ShortIdRegistry.ResolveEntityId(rawId) ?? rawId;
                            bool placed = false;
                            foreach (var group in es.selectionGroups)
                            {
                                if (group.selectedOptions.Count >= group.maxAmount) continue;
                                var opt = group.validOptions.FirstOrDefault(o =>
                                    string.Equals(o.entityID, id, StringComparison.Ordinal) &&
                                    !group.selectedOptions.Contains(o.cardAddress));
                                if (opt is not null)
                                {
                                    group.selectedOptions.Add(opt.cardAddress);
                                    placed = true;
                                    break;
                                }
                            }
                            if (!placed)
                            {
                                return ApiResult.Fail($"entityId {id} was not valid or exceeded group limits");
                            }
                        }
                    }
                    break;

                case ReparentSelection rs:
                    var transfers = req.transfers ?? new List<ReparentTransfer>();
                    foreach (var t in transfers)
                    {
                        var entId = ShortIdRegistry.ResolveEntityId(t.entityId);
                        var tgtId = ShortIdRegistry.ResolveEntityId(t.targetEntityId);
                        var opt = rs.reparentOptions.FirstOrDefault(o =>
                            string.Equals(o.entityID, entId, StringComparison.Ordinal) &&
                            string.IsNullOrEmpty(o.newParentEntityID));
                        if (opt is null)
                        {
                            return ApiResult.Fail($"Reparent option not found for entityId={t.entityId}");
                        }
                        opt.SetNewParentEntityID(tgtId ?? string.Empty);
                    }
                    break;

                case DamageSelection ds:
                    var assignments = req.damage ?? new List<DamageAssignment>();
                    foreach (var a in assignments)
                    {
                        var entId = ShortIdRegistry.ResolveEntityId(a.entityId);
                        var target = ds.finalDamageSelections.FirstOrDefault(f =>
                            string.Equals(f.entityID, entId, StringComparison.Ordinal));
                        if (target is null)
                        {
                            return ApiResult.Fail($"Damage target not found for entityId={a.entityId}");
                        }
                        target.newDamageCounters = a.newDamageCounters;
                    }
                    break;

                default:
                    return ApiResult.Fail($"Unsupported selection type: {answered.variableSelection?.GetType().Name}");
            }
        }

        if (!answered.ValidateSelection())
        {
            return ApiResult.Fail("Selection failed MatchLogic ValidateSelection() constraint check.");
        }

        // Dismiss open Unity UI menu, invoke OnFinished with the original selectionRequest
        // reference so InputRequestOperation completes cleanly, then send the answered
        // selection via MatchUserOperations.SelectInput.
        TryDismissSelectionMenu(activeOp, activeSelection, answered);

        GameReflect.InvokeOnFinished(activeOp, activeSelection);
        SelectionTracker.ClearIfMatches(activeOp);
        MatchUserOperations.SelectInput(answered, matchId);

        return ApiResult.Ok($"Selection resolved ({answered.variableSelection?.GetType().Name})");
    }

    private static FieldInfo? _promoMessageBarField;
    private static FieldInfo? _promoInitialActiveCardField;
    private static MethodInfo? _messageBarCloseMethod;
    private static bool _promoReflectionInitialized;

    internal static bool HasSelectedEntity(PlayerSelection? answered)
    {
        if (answered?.variableSelection is not EntitySelection es || es.selectionGroups is null)
        {
            return false;
        }
        foreach (var group in es.selectionGroups)
        {
            if (group?.selectedOptions is { Count: > 0 })
            {
                return true;
            }
        }
        return false;
    }

    private static void EnsurePromotionMenuReflection(Type menuType)
    {
        if (_promoReflectionInitialized) return;
        _promoReflectionInitialized = true;
        _promoMessageBarField = AccessTools.Field(menuType, "messageBar");
        _promoInitialActiveCardField = AccessTools.Field(menuType, "initialActiveCard");
        var barType = _promoMessageBarField?.FieldType ?? AccessTools.TypeByName("CentralMessageBar");
        if (barType is not null)
        {
            _messageBarCloseMethod = AccessTools.Method(barType, "Close");
        }
    }

    private static void DismissHandler(ISelectionRequestHandler handler, PlayerSelection answered)
    {
        var handlerType = handler.GetType();
        if (!string.Equals(handlerType.Name, "ActivePromotionDragMenu", StringComparison.Ordinal))
        {
            handler.DismissSelectionMenuByInterrupt();
            return;
        }

        EnsurePromotionMenuReflection(handlerType);

        try
        {
            var messageBar = _promoMessageBarField?.GetValue(handler);
            if (messageBar is not null && _messageBarCloseMethod is not null)
            {
                _messageBarCloseMethod.Invoke(messageBar, null);
            }
        }
        catch (Exception ex)
        {
            Metadata.Log.Warning($"ActivePromotionDragMenu messageBar.Close warning: {ex.Message}");
        }

        if (HasSelectedEntity(answered))
        {
            _promoInitialActiveCardField?.SetValue(handler, null);
        }

        try
        {
            handler.DismissSelectionMenuByInterrupt();
        }
        finally
        {
            _promoInitialActiveCardField?.SetValue(handler, null);
        }
    }

    private static void TryDismissSelectionMenu(
        InputRequestOperation activeOp,
        PlayerSelection activeSelection,
        PlayerSelection answered)
    {
        try
        {
            var menu = GameReflect.GetAssociatedMenu(activeOp);
            if (menu is not null)
            {
                DismissHandler(menu, answered);
                return;
            }

            Metadata.Log.Warning($"associatedSelectionMenu was null for selection {activeSelection.selectionID}; attempting fallback dismissal via SelectionOverlayOpener.");
            var opener = SelectionOverlayOpener.instance;
            if (opener is null) return;

            var bySelection = activeSelection.variableSelection?.variableSelectionSettings is { } settings
                ? opener.GetBattleMenu(settings.selectionMethod)
                : null;
            if (bySelection is ISelectionRequestHandler selectionHandler && IsMenuOpen(bySelection))
            {
                DismissHandler(selectionHandler, answered);
                Metadata.Log.Warning($"Fallback dismissed {bySelection.GetType().Name} for selection {activeSelection.selectionID}.");
                return;
            }

            var prizeMenu = opener.GetBattleMenu<PrizeCardSelectionMenu>();
            if (prizeMenu is not null && prizeMenu.IsOpen)
            {
                DismissHandler(prizeMenu, answered);
                Metadata.Log.Warning($"Fallback dismissed PrizeCardSelectionMenu for selection {activeSelection.selectionID}.");
                return;
            }

            var openerHandler = GameReflect.GetOpenerRequestHandler(opener);
            if (openerHandler is not null &&
                (openerHandler is not UnityEngine.Component comp || comp.gameObject.activeInHierarchy))
            {
                DismissHandler(openerHandler, answered);
                Metadata.Log.Warning($"Fallback dismissed {openerHandler.GetType().Name} via requestHandler for selection {activeSelection.selectionID}.");
            }
        }
        catch (Exception ex)
        {
            Metadata.Log.Warning($"DismissSelectionMenuByInterrupt warning: {ex.Message}");
        }
    }

    private static bool IsMenuOpen(BattleMenu menu)
    {
        if (menu is PrizeCardSelectionMenu prizeMenu)
        {
            return prizeMenu.IsOpen;
        }
        return menu.gameObject != null && menu.gameObject.activeInHierarchy;
    }
}
