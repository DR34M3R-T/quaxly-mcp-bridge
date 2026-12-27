using MatchLogic;
using Newtonsoft.Json;
using Quaxly.McpBridge.Decks;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match;

internal sealed class ActionRequest
{
    public string? type { get; set; }
    public string? entityId { get; set; }
    public string? targetEntityId { get; set; }
    public string? targetPos { get; set; }
    public string? actionGuid { get; set; }

    // Selection answer fields
    public int? selectedIndex { get; set; }
    public List<string>? entityIds { get; set; }
    public List<GroupSelectionRequest>? groupSelections { get; set; }
    public List<ReparentTransfer>? transfers { get; set; }
    public List<DamageAssignment>? damage { get; set; }
    public bool? auto { get; set; }
}

internal sealed class GroupSelectionRequest
{
    public int groupIndex { get; set; }
    public List<string>? entityIds { get; set; }
}

internal sealed class ReparentTransfer
{
    public string? entityId { get; set; }
    public string? targetEntityId { get; set; }
}

internal sealed class DamageAssignment
{
    public string? entityId { get; set; }
    public int newDamageCounters { get; set; }
}

internal static class ActionExecutor
{
    public static object GetActionsPayload()
    {
        var mm = BoardSerializer.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new { inMatch = false, mode = "none", actions = Array.Empty<object>() };
        }

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        if (activeSelection is not null)
        {
            return new
            {
                inMatch = true,
                mode = "selection",
                selection = BoardSerializer.SerializeSelection(activeSelection, board, activeOp, match.matchID)
            };
        }

        if (SelectionTracker.IsMulliganOpen)
        {
            return new
            {
                inMatch = true,
                mode = "selection",
                selection = BoardSerializer.SerializeMulliganConfirm()
            };
        }

        if ((!mm.IsMyTurn && !mm.IsSetupPhase) ||
            (!mm.IsSetupPhase && !mm.CanPerformNewActions) ||
            mm.IsOperationProcessing ||
            match.gameOver ||
            board.isGameOver)
        {
            return new
            {
                inMatch = true,
                mode = "wait",
                isMyTurn = mm.IsMyTurn,
                canPerformNewActions = mm.CanPerformNewActions,
                isOperationProcessing = mm.IsOperationProcessing,
                actions = Array.Empty<object>()
            };
        }

        var actions = EnumerateMainActions(mm, match, board);
        if (actions.Count == 0)
        {
            return new
            {
                inMatch = true,
                mode = "wait",
                isMyTurn = mm.IsMyTurn,
                canPerformNewActions = mm.CanPerformNewActions,
                isOperationProcessing = mm.IsOperationProcessing,
                actions = Array.Empty<object>()
            };
        }

        return new
        {
            inMatch = true,
            mode = "main",
            actions
        };
    }

    private static List<object> EnumerateMainActions(MatchManager mm, MatchInfo match, MatchBoard board)
    {
        var list = new List<object>();
        var accountId = GameReflect.GetMatchAccountId(match);
        var playerNum = match.isPlayer1 ? 1 : 2;
        var matchId = match.matchID;

        var selfHand = (match.isPlayer1 ? board.p1Hand : board.p2Hand) ?? new List<CardEntity>();
        var selfActive = match.isPlayer1 ? board.p1Active : board.p2Active;
        var selfBench = (match.isPlayer1 ? board.p1Bench : board.p2Bench) ?? new List<CardEntity>();
        var selfDiscard = (match.isPlayer1 ? board.p1Discard : board.p2Discard) ?? new List<CardEntity>();
        var oppActive = match.isPlayer1 ? board.p2Active : board.p1Active;
        var oppBench = (match.isPlayer1 ? board.p2Bench : board.p1Bench) ?? new List<CardEntity>();

        var activePos = match.isPlayer1 ? BoardPos.Player1Active : BoardPos.Player2Active;
        var benchPos = match.isPlayer1 ? BoardPos.Player1Bench : BoardPos.Player2Bench;

        var myPokemon = new List<CardEntity>();
        if (selfActive is not null) myPokemon.Add(selfActive);
        myPokemon.AddRange(selfBench);

        var oppPokemon = new List<CardEntity>();
        if (oppActive is not null) oppPokemon.Add(oppActive);
        oppPokemon.AddRange(oppBench);

        foreach (var card in selfHand)
        {
            var shortCardId = ShortIdRegistry.ToEntityShortId(matchId, card.entityID);

            // Place Basic to Active or Bench
            if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, activePos, matchId, accountId, default)))
            {
                list.Add(new
                {
                    type = "place",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetPos = activePos.ToString()
                });
            }
            if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, benchPos, matchId, accountId, default)))
            {
                list.Add(new
                {
                    type = "place",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetPos = benchPos.ToString()
                });
            }
            bool isStadiumCard = card.cardSource?.cardFormat == CardFormat.TrainerStadium ||
                                 string.Equals(CardInfoService.GetCardTag(card), "Stadium", StringComparison.Ordinal);
            if (isStadiumCard && TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, BoardPos.BoardStadium, matchId, accountId, default)))
            {
                list.Add(new
                {
                    type = "place",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetPos = BoardPos.BoardStadium.ToString()
                });
            }

            // Attach Energy/Tool or Evolve onto my Pokemon (and attachable tools onto opponent Pokemon)
            var attachTargets = new List<string>();
            var evolveTargets = new List<string>();
            foreach (var target in myPokemon)
            {
                var shortTargetId = ShortIdRegistry.ToEntityShortId(matchId, target.entityID);
                if (TryCan(() => MatchUserOperations.CanAttachCard(card.entityID, target.entityID, matchId, accountId, default)))
                {
                    attachTargets.Add(shortTargetId);
                }
                if (TryCan(() => MatchUserOperations.CanEvolveCard(card.entityID, target.entityID, matchId, accountId, default)))
                {
                    evolveTargets.Add(shortTargetId);
                }
            }
            foreach (var target in oppPokemon)
            {
                var shortTargetId = ShortIdRegistry.ToEntityShortId(matchId, target.entityID);
                if (TryCan(() => MatchUserOperations.CanAttachCard(card.entityID, target.entityID, matchId, accountId, default)))
                {
                    attachTargets.Add(shortTargetId);
                }
            }
            if (attachTargets.Count > 0)
            {
                list.Add(new
                {
                    type = "attach",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetIds = attachTargets
                });
            }
            if (evolveTargets.Count > 0)
            {
                list.Add(new
                {
                    type = "evolve",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetIds = evolveTargets
                });
            }

            // Use Trainer/Supporter/Item/Stadium from hand
            IEnumerable<MatchAction> handActions;
            try
            {
                handActions = (IEnumerable<MatchAction>?)card.GetUseActions(false) ?? card.cardSource?.useActions ?? new List<CardAction>();
            }
            catch
            {
                handActions = card.cardSource?.useActions ?? new List<CardAction>();
            }
            foreach (var act in handActions)
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(card.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    list.Add(new
                    {
                        type = "use",
                        entityId = shortCardId,
                        cardName = card.cardName,
                        actionGuid = ShortIdRegistry.ToActionShortId(matchId, act.actionGuid),
                        actionName = string.Equals(act.actionName, card.cardName, StringComparison.Ordinal) ? null : act.actionName
                    });
                }
            }
        }

        // In-play abilities & attacks (includes tool-granted & modified actions)
        foreach (var poke in myPokemon)
        {
            var shortPokeId = ShortIdRegistry.ToEntityShortId(matchId, poke.entityID);
            List<MatchAction> useActions;
            try
            {
                useActions = poke.GetUseActions(false) ?? new List<MatchAction>();
            }
            catch
            {
                useActions = new List<MatchAction>();
            }

            foreach (var act in useActions)
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(poke.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    var isAttack = act.actionType == ActionType.Attack;
                    string? previewDamage = null;
                    if (isAttack && ReferenceEquals(poke, selfActive))
                    {
                        var cardInfo = BoardSerializer.TryGetCardInfo(mm, poke.entityID);
                        var (printedDmg, _) = CardInfoService.LookupActionMeta(poke, act.actionName);
                        previewDamage = BoardSerializer.FormatAttackPreviewDamage(cardInfo, act, printedDmg);
                    }
                    list.Add(new
                    {
                        type = isAttack ? "attack" : "use",
                        entityId = shortPokeId,
                        cardName = poke.cardName,
                        actionGuid = ShortIdRegistry.ToActionShortId(matchId, act.actionGuid),
                        actionName = act.actionName,
                        previewDamage
                    });
                }
            }
        }

        // Stadium in play (e.g. Grand Tree, Artazon, Mesagoza, Academy at Night)
        if (board.stadium is not null)
        {
            var shortStadiumId = ShortIdRegistry.ToEntityShortId(matchId, board.stadium.entityID);
            List<MatchAction> stadiumActions;
            try
            {
                stadiumActions = board.stadium.GetUseActions(false) ?? new List<MatchAction>();
            }
            catch
            {
                stadiumActions = new List<MatchAction>();
            }

            foreach (var act in stadiumActions)
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(board.stadium.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    list.Add(new
                    {
                        type = "use",
                        entityId = shortStadiumId,
                        cardName = board.stadium.cardName,
                        actionGuid = ShortIdRegistry.ToActionShortId(matchId, act.actionGuid),
                        actionName = act.actionName
                    });
                }
            }
        }

        // Discard pile abilities (e.g. Propagation Exeggcute, Restoration Darkrai-GX)
        foreach (var discCard in selfDiscard)
        {
            List<MatchAction> discActions;
            try
            {
                discActions = discCard.GetUseActions(false) ?? new List<MatchAction>();
            }
            catch
            {
                discActions = new List<MatchAction>();
            }

            foreach (var act in discActions)
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(discCard.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    list.Add(new
                    {
                        type = "use",
                        entityId = ShortIdRegistry.ToEntityShortId(matchId, discCard.entityID),
                        cardName = discCard.cardName,
                        actionGuid = ShortIdRegistry.ToActionShortId(matchId, act.actionGuid),
                        actionName = act.actionName
                    });
                }
            }
        }

        if (match.canRetreat)
        {
            list.Add(new { type = "retreat" });
        }

        bool hasEndTurn = TryCan(() => MatchUserOperations.CanEndTurn(match, accountId, playerNum, default)) || match.canEndTurn;
        if (hasEndTurn)
        {
            list.Add(new { type = "endTurn" });
        }

        return list;
    }

    public static object ExecuteAction(string jsonBody)
    {
        ActionRequest? req;
        try
        {
            req = JsonConvert.DeserializeObject<ActionRequest>(jsonBody);
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"Invalid JSON: {ex.Message}" };
        }

        if (req is null || string.IsNullOrWhiteSpace(req.type))
        {
            return new { ok = false, error = "Missing 'type' field." };
        }

        var mm = BoardSerializer.SafeGetMatchManager();
        var match = mm?.currentMatch;
        if (mm is null || match is null)
        {
            return new { ok = false, error = "Not currently in a match." };
        }

        var matchId = match.matchID;
        req.entityId = ShortIdRegistry.ResolveEntityId(req.entityId);
        req.targetEntityId = ShortIdRegistry.ResolveEntityId(req.targetEntityId);
        req.actionGuid = ShortIdRegistry.ResolveActionGuid(req.actionGuid);

        if (string.Equals(req.type, "selection", StringComparison.OrdinalIgnoreCase))
        {
            return ExecuteSelection(req, matchId);
        }

        var shortEnt = ShortIdRegistry.ToEntityShortId(matchId, req.entityId);
        var shortTgt = ShortIdRegistry.ToEntityShortId(matchId, req.targetEntityId);
        var shortAct = ShortIdRegistry.ToActionShortId(matchId, req.actionGuid);
        var accountId = GameReflect.GetMatchAccountId(match);
        var playerNum = match.isPlayer1 ? 1 : 2;

        switch (req.type.ToLowerInvariant())
        {
            case "place":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.targetPos))
                    return new { ok = false, error = "place requires entityId and targetPos" };
                if (!Enum.TryParse<BoardPos>(req.targetPos, true, out var pos))
                    return new { ok = false, error = $"Invalid targetPos: {req.targetPos}" };
                if (!TryCan(() => MatchUserOperations.CanPlaceCard(req.entityId, pos, matchId, accountId, default)))
                    return new { ok = false, error = $"Illegal action: cannot place {shortEnt} to {pos}." };
                MatchUserOperations.PlaceCard(req.entityId, pos, matchId);
                return new { ok = true, executed = $"place {shortEnt}->{pos}" };

            case "attach":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.targetEntityId))
                    return new { ok = false, error = "attach requires entityId and targetEntityId" };
                if (!TryCan(() => MatchUserOperations.CanAttachCard(req.entityId, req.targetEntityId, matchId, accountId, default)))
                    return new { ok = false, error = $"Illegal action: cannot attach {shortEnt} to {shortTgt} (note: evolving changes a Pokemon's entityId to the evolution card's entityId)." };
                MatchUserOperations.AttachCard(req.entityId, req.targetEntityId, matchId);
                return new { ok = true, executed = $"attach {shortEnt}->{shortTgt}" };

            case "evolve":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.targetEntityId))
                    return new { ok = false, error = "evolve requires entityId and targetEntityId" };
                if (!TryCan(() => MatchUserOperations.CanEvolveCard(req.entityId, req.targetEntityId, matchId, accountId, default)))
                    return new { ok = false, error = $"Illegal action: cannot evolve {shortTgt} with {shortEnt}." };
                MatchUserOperations.EvolveCard(req.entityId, req.targetEntityId, matchId);
                return new { ok = true, executed = $"evolve {shortEnt}->{shortTgt}" };

            case "use":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.actionGuid))
                    return new { ok = false, error = "use requires entityId and actionGuid" };
                if (!TryCan(() => MatchUserOperations.CanUseCard(req.entityId, req.actionGuid, matchId, accountId, playerNum, default)))
                    return new { ok = false, error = $"Illegal action: cannot use {shortEnt} ({shortAct})." };
                MatchUserOperations.UseCard(req.entityId, req.actionGuid, matchId);
                return new { ok = true, executed = $"use {shortEnt} ({shortAct})" };

            case "attack":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.actionGuid))
                    return new { ok = false, error = "attack requires entityId and actionGuid" };
                if (!TryCan(() => MatchUserOperations.CanUseCard(req.entityId, req.actionGuid, matchId, accountId, playerNum, default)))
                    return new { ok = false, error = $"Illegal action: cannot attack with {shortEnt} ({shortAct})." };
                MatchUserOperations.AttackCard(req.entityId, req.actionGuid, matchId);
                return new { ok = true, executed = $"attack {shortEnt} ({shortAct})" };

            case "retreat":
                if (!match.canRetreat)
                    return new { ok = false, error = "Illegal action: cannot retreat right now." };
                MatchUserOperations.Retreat(matchId);
                return new { ok = true, executed = "Retreat" };

            case "endturn":
                if (!(TryCan(() => MatchUserOperations.CanEndTurn(match, accountId, playerNum, default)) || match.canEndTurn))
                    return new { ok = false, error = "Illegal action: cannot end turn right now." };
                MatchUserOperations.EndTurn(matchId, false);
                return new { ok = true, executed = "EndTurn" };

            case "readyup":
                MatchUserOperations.MatchReadyUp(matchId);
                return new { ok = true, executed = "MatchReadyUp" };

            case "concede":
                MatchUserOperations.Concede(matchId);
                return new { ok = true, executed = "Concede" };

            default:
                return new { ok = false, error = $"Unknown action type: {req.type}" };
        }
    }

    private static object ExecuteSelection(ActionRequest req, string matchId)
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

    private static bool TryCan(Func<bool> check)
    {
        try
        {
            return check();
        }
        catch
        {
            return false;
        }
    }
}
