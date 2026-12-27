using MatchLogic;
using Quaxly.McpBridge.Match.Actions;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.State;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.Selection;

internal static class SelectionExecutor
{
    public static object ExecuteSelection(ActionRequest req, string matchId)
    {
        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        if (activeOp is null || activeSelection is null)
        {
            if (SelectionTracker.IsMulliganOpen)
            {
                SelectionTracker.CloseMulliganIfOpen();
                return new { ok = true, executed = "Selection resolved (MulliganConfirm)" };
            }
            return new { ok = false, error = "No active selection prompt right now." };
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
                        return new { ok = false, error = $"Invalid selectedIndex for TextSelection (0..{ts.options.Count - 1})" };
                    ts.selectedIndex = req.selectedIndex.Value;
                    break;

                case ActionSelection act:
                    if (!req.selectedIndex.HasValue || req.selectedIndex.Value < 0 || req.selectedIndex.Value >= act.options.Count)
                        return new { ok = false, error = $"Invalid selectedIndex for ActionSelection (0..{act.options.Count - 1})" };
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
                                return new { ok = false, error = $"Invalid groupIndex: {gs.groupIndex}" };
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
                                    return new { ok = false, error = $"entityId {id} is not valid or exceeds limit in group {gs.groupIndex}" };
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
                                return new { ok = false, error = $"entityId {id} was not valid or exceeded group limits" };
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
                            return new { ok = false, error = $"Reparent option not found for entityId={t.entityId}" };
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
                            return new { ok = false, error = $"Damage target not found for entityId={a.entityId}" };
                        }
                        target.newDamageCounters = a.newDamageCounters;
                    }
                    break;

                default:
                    return new { ok = false, error = $"Unsupported selection type: {answered.variableSelection?.GetType().Name}" };
            }
        }

        if (!answered.ValidateSelection())
        {
            return new { ok = false, error = "Selection failed MatchLogic ValidateSelection() constraint check." };
        }

        // Dismiss open Unity UI menu, invoke OnFinished with the original selectionRequest
        // reference so InputRequestOperation completes cleanly, then send the answered
        // selection via MatchUserOperations.SelectInput.
        try
        {
            GameReflect.GetAssociatedMenu(activeOp)?.DismissSelectionMenuByInterrupt();
        }
        catch (Exception ex)
        {
            Metadata.Log.Warning($"DismissSelectionMenuByInterrupt warning: {ex.Message}");
        }

        GameReflect.InvokeOnFinished(activeOp, activeSelection);
        SelectionTracker.ClearIfMatches(activeOp);
        MatchUserOperations.SelectInput(answered, matchId);

        return new { ok = true, executed = $"Selection resolved ({answered.variableSelection?.GetType().Name})" };
    }
}
