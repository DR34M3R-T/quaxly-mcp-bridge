using MatchLogic;
using Newtonsoft.Json;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.Selection;
using Quaxly.McpBridge.Match.State;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.Actions;

internal static class ActionExecutor
{
    public static ActionsPayload GetActionsPayload()
    {
        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new ActionsPayload { inMatch = false, mode = "none", actions = Array.Empty<MainActionItem>() };
        }

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        if (activeSelection is not null)
        {
            return new ActionsPayload
            {
                inMatch = true,
                mode = "selection",
                selection = SelectionSerializer.SerializeSelection(activeSelection, board, activeOp, match.matchID)
            };
        }

        if (SelectionTracker.IsMulliganOpen)
        {
            return new ActionsPayload
            {
                inMatch = true,
                mode = "selection",
                selection = SelectionSerializer.SerializeMulliganConfirm()
            };
        }

        if ((!mm.IsMyTurn && !mm.IsSetupPhase) ||
            (!mm.IsSetupPhase && !mm.CanPerformNewActions) ||
            mm.IsOperationProcessing ||
            match.gameOver ||
            board.isGameOver)
        {
            return WaitPayload(mm);
        }

        var actions = EnumerateMainActions(mm, match, board);
        if (actions.Count == 0)
        {
            return WaitPayload(mm);
        }

        return new ActionsPayload
        {
            inMatch = true,
            mode = "main",
            actions = actions
        };
    }

    private static ActionsPayload WaitPayload(MatchManager mm) => new()
    {
        inMatch = true,
        mode = "wait",
        isMyTurn = mm.IsMyTurn,
        canPerformNewActions = mm.CanPerformNewActions,
        isOperationProcessing = mm.IsOperationProcessing,
        actions = Array.Empty<MainActionItem>()
    };

    private static List<MatchAction> SafeGetUseActions(CardEntity card)
    {
        try
        {
            return card.GetUseActions(false) ?? new List<MatchAction>();
        }
        catch
        {
            return new List<MatchAction>();
        }
    }

    internal static bool IsSetupTransitionLag(bool isSetupPhase, bool isMyTurn, int currentTurn, bool hasNonSetupAction) =>
        isSetupPhase && (currentTurn >= 1 || (!isMyTurn && hasNonSetupAction));

    private static List<MainActionItem> EnumerateMainActions(MatchManager mm, MatchInfo match, MatchBoard board)
    {
        var list = new List<MainActionItem>();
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

        if (mm.IsSetupPhase)
        {
            if (IsSetupTransitionLag(true, mm.IsMyTurn, BattleLogTracker.CurrentTurn, false))
            {
                return list;
            }
            if (!mm.IsMyTurn)
            {
                bool hasAttachDuringSetupLag = false;
                foreach (var card in selfHand)
                {
                    foreach (var target in myPokemon)
                    {
                        if (TryCan(() => MatchUserOperations.CanAttachCard(card.entityID, target.entityID, matchId, accountId, default)))
                        {
                            hasAttachDuringSetupLag = true;
                            break;
                        }
                    }
                    if (hasAttachDuringSetupLag) break;
                }
                if (IsSetupTransitionLag(true, false, BattleLogTracker.CurrentTurn, hasAttachDuringSetupLag))
                {
                    return list;
                }
            }

            foreach (var card in selfHand)
            {
                var shortCardId = ShortIdRegistry.ToEntityShortId(matchId, card.entityID);
                if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, activePos, matchId, accountId, default)))
                {
                    list.Add(new MainActionItem
                    {
                        type = "place",
                        entityId = shortCardId,
                        cardName = card.cardName,
                        targetPos = activePos.ToString()
                    });
                }
                if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, benchPos, matchId, accountId, default)))
                {
                    list.Add(new MainActionItem
                    {
                        type = "place",
                        entityId = shortCardId,
                        cardName = card.cardName,
                        targetPos = benchPos.ToString()
                    });
                }
            }

            if (TryCan(() => MatchUserOperations.CanEndTurn(match, accountId, playerNum, default)) || match.canEndTurn)
            {
                list.Add(new MainActionItem { type = "endTurn" });
            }

            return list;
        }

        foreach (var card in selfHand)
        {
            var shortCardId = ShortIdRegistry.ToEntityShortId(matchId, card.entityID);

            // Place Basic to Active or Bench
            if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, activePos, matchId, accountId, default)))
            {
                list.Add(new MainActionItem
                {
                    type = "place",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetPos = activePos.ToString()
                });
            }
            if (TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, benchPos, matchId, accountId, default)))
            {
                list.Add(new MainActionItem
                {
                    type = "place",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetPos = benchPos.ToString()
                });
            }
            bool isStadiumCard = card.cardSource?.cardFormat == CardFormat.TrainerStadium ||
                                 string.Equals(EntityHelper.GetCardTag(card), "Stadium", StringComparison.Ordinal);
            if (isStadiumCard && TryCan(() => MatchUserOperations.CanPlaceCard(card.entityID, BoardPos.BoardStadium, matchId, accountId, default)))
            {
                list.Add(new MainActionItem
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
                list.Add(new MainActionItem
                {
                    type = "attach",
                    entityId = shortCardId,
                    cardName = card.cardName,
                    targetIds = attachTargets
                });
            }
            if (evolveTargets.Count > 0)
            {
                list.Add(new MainActionItem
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
                    list.Add(new MainActionItem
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
            foreach (var act in SafeGetUseActions(poke))
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(poke.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    var isAttack = act.actionType == ActionType.Attack;
                    string? previewDamage = null;
                    if (isAttack && ReferenceEquals(poke, selfActive))
                    {
                        var cardInfo = EntityHelper.TryGetCardInfo(mm, poke.entityID);
                        var (printedDmg, _) = EntityHelper.LookupActionMeta(poke, act.actionName);
                        previewDamage = PokemonSerializer.FormatAttackPreviewDamage(cardInfo, act, printedDmg);
                    }
                    list.Add(new MainActionItem
                    {
                        type = isAttack ? "attack" : "use",
                        entityId = shortPokeId,
                        cardName = poke.cardName,
                        actionGuid = ShortIdRegistry.ToActionShortId(matchId, act.actionGuid),
                        actionName = act.actionName,
                        previewDamage = previewDamage
                    });
                }
            }
        }

        // Stadium in play (e.g. Grand Tree, Artazon, Mesagoza, Academy at Night)
        if (board.stadium is not null)
        {
            var shortStadiumId = ShortIdRegistry.ToEntityShortId(matchId, board.stadium.entityID);
            foreach (var act in SafeGetUseActions(board.stadium))
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(board.stadium.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    list.Add(new MainActionItem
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
            foreach (var act in SafeGetUseActions(discCard))
            {
                if (TryCan(() => MatchUserOperations.CanUseCard(discCard.entityID, act.actionGuid, matchId, accountId, playerNum, default)))
                {
                    list.Add(new MainActionItem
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
            list.Add(new MainActionItem { type = "retreat" });
        }

        bool hasEndTurn = TryCan(() => MatchUserOperations.CanEndTurn(match, accountId, playerNum, default)) || match.canEndTurn;
        if (hasEndTurn)
        {
            list.Add(new MainActionItem { type = "endTurn" });
        }

        return list;
    }

    public static ApiResult ExecuteAction(string jsonBody)
    {
        ActionRequest? req;
        try
        {
            req = JsonConvert.DeserializeObject<ActionRequest>(jsonBody);
        }
        catch (Exception ex)
        {
            return ApiResult.Fail($"Invalid JSON: {ex.Message}");
        }

        if (req is null || string.IsNullOrWhiteSpace(req.type))
        {
            return ApiResult.Fail("Missing 'type' field.");
        }

        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        if (mm is null || match is null)
        {
            return ApiResult.Fail("Not currently in a match.");
        }

        var matchId = match.matchID;
        req.entityId = ShortIdRegistry.ResolveEntityId(req.entityId);
        req.targetEntityId = ShortIdRegistry.ResolveEntityId(req.targetEntityId);
        req.actionGuid = ShortIdRegistry.ResolveActionGuid(req.actionGuid);

        if (string.Equals(req.type, "selection", StringComparison.OrdinalIgnoreCase))
        {
            return SelectionExecutor.ExecuteSelection(req, matchId);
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
                    return ApiResult.Fail("place requires entityId and targetPos");
                if (!Enum.TryParse<BoardPos>(req.targetPos, true, out var pos))
                    return ApiResult.Fail($"Invalid targetPos: {req.targetPos}");
                if (!TryCan(() => MatchUserOperations.CanPlaceCard(req.entityId, pos, matchId, accountId, default)))
                    return ApiResult.Fail($"Illegal action: cannot place {shortEnt} to {pos}.");
                MatchUserOperations.PlaceCard(req.entityId, pos, matchId);
                return ApiResult.Ok($"place {shortEnt}->{pos}");

            case "attach":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.targetEntityId))
                    return ApiResult.Fail("attach requires entityId and targetEntityId");
                if (!TryCan(() => MatchUserOperations.CanAttachCard(req.entityId, req.targetEntityId, matchId, accountId, default)))
                    return ApiResult.Fail($"Illegal action: cannot attach {shortEnt} to {shortTgt} (note: evolving changes a Pokemon's entityId to the evolution card's entityId).");
                MatchUserOperations.AttachCard(req.entityId, req.targetEntityId, matchId);
                return ApiResult.Ok($"attach {shortEnt}->{shortTgt}");

            case "evolve":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.targetEntityId))
                    return ApiResult.Fail("evolve requires entityId and targetEntityId");
                if (!TryCan(() => MatchUserOperations.CanEvolveCard(req.entityId, req.targetEntityId, matchId, accountId, default)))
                    return ApiResult.Fail($"Illegal action: cannot evolve {shortTgt} with {shortEnt}.");
                MatchUserOperations.EvolveCard(req.entityId, req.targetEntityId, matchId);
                return ApiResult.Ok($"evolve {shortEnt}->{shortTgt}");

            case "use":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.actionGuid))
                    return ApiResult.Fail("use requires entityId and actionGuid");
                if (!TryCan(() => MatchUserOperations.CanUseCard(req.entityId, req.actionGuid, matchId, accountId, playerNum, default)))
                    return ApiResult.Fail($"Illegal action: cannot use {shortEnt} ({shortAct}).");
                MatchUserOperations.UseCard(req.entityId, req.actionGuid, matchId);
                return ApiResult.Ok($"use {shortEnt} ({shortAct})");

            case "attack":
                if (string.IsNullOrEmpty(req.entityId) || string.IsNullOrEmpty(req.actionGuid))
                    return ApiResult.Fail("attack requires entityId and actionGuid");
                if (!TryCan(() => MatchUserOperations.CanUseCard(req.entityId, req.actionGuid, matchId, accountId, playerNum, default)))
                    return ApiResult.Fail($"Illegal action: cannot attack with {shortEnt} ({shortAct}).");
                MatchUserOperations.AttackCard(req.entityId, req.actionGuid, matchId);
                return ApiResult.Ok($"attack {shortEnt} ({shortAct})");

            case "retreat":
                if (!match.canRetreat)
                    return ApiResult.Fail("Illegal action: cannot retreat right now.");
                MatchUserOperations.Retreat(matchId);
                return ApiResult.Ok("Retreat");

            case "endturn":
                if (!(TryCan(() => MatchUserOperations.CanEndTurn(match, accountId, playerNum, default)) || match.canEndTurn))
                    return ApiResult.Fail("Illegal action: cannot end turn right now.");
                MatchUserOperations.EndTurn(matchId, false);
                return ApiResult.Ok("EndTurn");

            case "readyup":
                MatchUserOperations.MatchReadyUp(matchId);
                return ApiResult.Ok("MatchReadyUp");

            case "concede":
                MatchUserOperations.Concede(matchId);
                return ApiResult.Ok("Concede");

            default:
                return ApiResult.Fail($"Unknown action type: {req.type}");
        }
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
