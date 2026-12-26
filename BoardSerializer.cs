using System.Text.RegularExpressions;
using MatchLogic;
using RainierClientSDK;

namespace Quaxly.McpBridge;

internal static class BoardSerializer
{
    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceCollapseRegex = new(@"\s+", RegexOptions.Compiled);
    public static bool IsLobbyReady()
    {
        try
        {
            var mm = SafeGetMatchManager();
            if (mm?.currentMatch is not null) return false;
            return GameManager.instance?.initializedManagers == true &&
                   MainMenuSingleton.Instance is not null &&
                   MainMenuSingleton.CurrentOpenScreen is not null;
        }
        catch
        {
            return false;
        }
    }

    public static string GetActiveSceneName()
    {
        try
        {
            return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static object BuildHealthPayload()
    {
        var mm = SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        bool inMatch = mm is not null && match is not null && board is not null;
        return new
        {
            ok = true,
            plugin = Metadata.PluginId,
            version = Metadata.PluginVersion,
            sceneName = GetActiveSceneName(),
            inLobby = !inMatch && IsLobbyReady(),
            inMatch,
            inMatchQueue = SafeGetInMatchQueue(),
            matchId = match?.matchID
        };
    }

    private static bool SafeGetInMatchQueue()
    {
        try
        {
            return NetworkMatchController.inMatchQueue;
        }
        catch
        {
            return false;
        }
    }

    public static object BuildPollPayload()
    {
        var mm = SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new { inMatch = false, inMatchQueue = SafeGetInMatchQueue(), debugMarkCount = DebugSnapshot.HotkeyMarkCount };
        }

        BattleLogTracker.EnsureMatch(match.matchID);
        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        bool hasSelection = activeSelection is not null || SelectionTracker.IsMulliganOpen;
        string? selectionId = activeSelection?.selectionID ?? (SelectionTracker.IsMulliganOpen ? SelectionTracker.MulliganSelectionId : null);
        bool setupReady = mm.IsSetupPhase && !match.canEndTurn && GameReflect.IsEndTurnPressed(mm);

        return new
        {
            inMatch = true,
            inMatchQueue = SafeGetInMatchQueue(),
            matchId = match.matchID,
            gameOver = match.gameOver || board.isGameOver,
            isMyTurn = mm.IsMyTurn,
            isSetupPhase = mm.IsSetupPhase,
            setupReady,
            canPerformNewActions = mm.CanPerformNewActions,
            isOperationProcessing = mm.IsOperationProcessing,
            canEndTurn = match.canEndTurn,
            turnNumber = BattleLogTracker.CurrentTurn,
            latestEventSeq = BattleLogTracker.LatestSeq,
            hasSelection,
            selectionId,
            debugMarkCount = DebugSnapshot.HotkeyMarkCount
        };
    }

    public static object BuildStatePayload(int? sinceEventSeq = null, bool includeSelfEvents = false)
    {
        var mm = SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new { inMatch = false };
        }

        BattleLogTracker.EnsureMatch(match.matchID);

        var stateInfo = new StateInformation { isGameActive = true };
        var isP1 = match.isPlayer1;
        var selfActive = isP1 ? board.p1Active : board.p2Active;
        var oppActive = isP1 ? board.p2Active : board.p1Active;
        var selfBench = isP1 ? board.p1Bench : board.p2Bench;
        var oppBench = isP1 ? board.p2Bench : board.p1Bench;
        var selfHand = isP1 ? board.p1Hand : board.p2Hand;
        var oppHand = isP1 ? board.p2Hand : board.p1Hand;
        var selfDeck = isP1 ? board.p1Deck : board.p2Deck;
        var oppDeck = isP1 ? board.p2Deck : board.p1Deck;
        var selfDiscard = isP1 ? board.p1Discard : board.p2Discard;
        var oppDiscard = isP1 ? board.p2Discard : board.p1Discard;
        var selfLost = isP1 ? board.p1LostZone : board.p2LostZone;
        var oppLost = isP1 ? board.p2LostZone : board.p1LostZone;
        var selfPrizes = isP1 ? board.p1Prize : board.p2Prize;
        var oppPrizes = isP1 ? board.p2Prize : board.p1Prize;

        var selfPlayerEntity = isP1 ? board.player1 : board.player2;
        var oppPlayerEntity = isP1 ? board.player2 : board.player1;

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        var matchId = match.matchID;

        List<string>? compactEvents = sinceEventSeq.HasValue
            ? BattleLogTracker.GetCompactEventsSince(sinceEventSeq.Value, includeSelfEvents)
            : null;

        var selfEffects = SerializeEntityEffects(
            board,
            selfPlayerEntity,
            stateInfo,
            match.myPlayerInfo?.posStatusEffects,
            match.myPlayerInfo?.negsStatusEffects);
        var oppEffects = SerializeEntityEffects(
            board,
            oppPlayerEntity,
            stateInfo,
            match.opPlayerInfo?.posStatusEffects,
            match.opPlayerInfo?.negsStatusEffects);

        var benchLimitSelf = match.myPlayerInfo?.benchLimit ?? 5;
        var supporterLimit = match.myPlayerInfo?.supporterLimit ?? 1;
        var energyLimit = match.myPlayerInfo?.energyLimit ?? 1;
        var benchLimitOpp = match.opPlayerInfo?.benchLimit ?? 5;
        var selfBenchList = (selfBench ?? new List<CardEntity>()).Select(p => SerializePokemon(p, board, stateInfo, matchId, true, false, mm)).ToList();
        var oppBenchList = (oppBench ?? new List<CardEntity>()).Select(p => SerializePokemon(p, board, stateInfo, matchId, false, false, mm)).ToList();
        bool isOver = match.gameOver || board.isGameOver;

        return new
        {
            inMatch = true,
            matchId,
            isMyTurn = mm.IsMyTurn,
            isSetupPhase = mm.IsSetupPhase ? (bool?)true : null,
            turnNumber = BattleLogTracker.CurrentTurn,
            latestEventSeq = BattleLogTracker.LatestSeq,
            newEvents = compactEvents,
            gameOver = isOver ? (bool?)true : null,
            winner = isOver ? (int?)match.winner : null,
            stadium = board.stadium is not null ? SerializeCardBrief(board.stadium, matchId) : null,
            self = new
            {
                benchLimit = benchLimitSelf != 5 ? (int?)benchLimitSelf : null,
                supporterLimit = supporterLimit != 1 ? (int?)supporterLimit : null,
                energyLimit = energyLimit != 1 ? (int?)energyLimit : null,
                playerEffects = selfEffects.Count > 0 ? selfEffects : null,
                active = selfActive is not null ? SerializePokemon(selfActive, board, stateInfo, matchId, true, true, mm) : null,
                bench = selfBenchList.Count > 0 ? selfBenchList : null,
                hand = (selfHand ?? new List<CardEntity>()).Select(c => SerializeCardDetailed(c, matchId)).ToList(),
                deckCount = selfDeck?.Count ?? 0,
                prizesRemaining = selfPrizes?.Count ?? 0,
                discard = AggregateCardCounts(selfDiscard),
                lostZone = AggregateCardCounts(selfLost)
            },
            opponent = new
            {
                benchLimit = benchLimitOpp != 5 ? (int?)benchLimitOpp : null,
                playerEffects = oppEffects.Count > 0 ? oppEffects : null,
                active = oppActive is not null ? SerializePokemon(oppActive, board, stateInfo, matchId, false, true, mm) : null,
                bench = oppBenchList.Count > 0 ? oppBenchList : null,
                handCount = oppHand?.Count ?? 0,
                deckCount = oppDeck?.Count ?? 0,
                prizesRemaining = oppPrizes?.Count ?? 0,
                discard = AggregateCardCounts(oppDiscard),
                lostZone = AggregateCardCounts(oppLost)
            },
            pendingSelection = activeSelection is not null
                ? SerializeSelection(activeSelection, board, activeOp, matchId, stateInfo)
                : (SelectionTracker.IsMulliganOpen ? SerializeMulliganConfirm() : null)
        };
    }

    public static object SerializeMulliganConfirm() => new
    {
        selectionId = SelectionTracker.MulliganSelectionId,
        originCardEntityId = (string?)null,
        originCard = (string?)null,
        originActionRefId = (string?)null,
        selectionTime = 30,
        details = new
        {
            kind = "MulliganConfirm",
            mode = SelectionTracker.ActiveMulliganMode,
            options = new[] { new { index = 0, text = "Done" } }
        }
    };

    private static string? ResolveSelectionPrompt(VariableSelection vs)
    {
        var plLocId = vs.variableSelectionSettings?.plLocID;
        if (!string.IsNullOrWhiteSpace(plLocId))
        {
            try
            {
                var localized = MatchLocalizationUtils.UpdateSelectionLocStrings(plLocId, vs.locParams);
                if (!string.IsNullOrWhiteSpace(localized))
                {
                    var cleaned = WhitespaceCollapseRegex.Replace(RichTextTagRegex.Replace(localized, " "), " ").Trim();
                    if (!string.IsNullOrEmpty(cleaned))
                    {
                        return cleaned;
                    }
                }
            }
            catch
            {
                // fallback below
            }
            return plLocId;
        }

        var sub = vs.subActionType.ToString();
        return !string.IsNullOrWhiteSpace(sub) &&
               !string.Equals(sub, "None", StringComparison.OrdinalIgnoreCase)
            ? sub
            : null;
    }

    private static object SerializeActionSelection(
        ActionSelection act,
        MatchBoard board,
        string? originCardEntityId,
        string? originCard,
        string? matchId)
    {
        var mm = SafeGetMatchManager();
        var originCardInfo = TryGetCardInfo(mm, originCardEntityId);
        return new
        {
            kind = "ActionSelection",
            originCard,
            options = act.options.Select((opt, idx) =>
            {
                var action = board.GetActionByGUID(opt.actionGUID);
                var parentCe = board.GetEntityByID(opt.parentEntityID) as CardEntity;
                var (printedDmg, _) = parentCe is not null
                    ? CardInfoService.LookupActionMeta(parentCe, action?.actionName)
                    : (null, false);
                var previewDamage =
                    FormatAttackPreviewDamage(originCardInfo, action, printedDmg) ??
                    FormatAttackPreviewDamage(TryGetCardInfo(mm, opt.parentEntityID), action, printedDmg);
                return new
                {
                    index = idx,
                    actionGuid = ShortIdRegistry.ToActionShortId(matchId, opt.actionGUID),
                    actionName = action?.actionName ?? opt.actionGUID,
                    parentEntityId = ShortIdRegistry.ToEntityShortId(matchId, opt.parentEntityID),
                    damage = printedDmg,
                    previewDamage,
                    isSelectable = opt.isSelectable
                };
            }).ToList()
        };
    }

    public static object? SerializeSelection(PlayerSelection sel, MatchBoard board, InputRequestOperation? activeOp = null, string? matchId = null, StateInformation? stateInfo = null)
    {
        var vs = sel.variableSelection;
        if (vs is null) return null;

        var originCard = board.GetEntityByID(sel.originCardEntityID) is CardEntity originCe
            ? originCe.cardName
            : null;
        var prompt = ResolveSelectionPrompt(vs);

        object details = vs switch
        {
            TextSelection ts => new
            {
                kind = "TextSelection",
                originCard,
                selectionType = ts.selectionType.ToString(),
                options = ts.options.Select((opt, idx) => new { index = idx, text = opt }).ToList()
            },
            ActionSelection act => SerializeActionSelection(act, board, sel.originCardEntityID, originCard, matchId),
            EntitySelection es => SerializeEntitySelection(activeOp, es, board, originCard, matchId, stateInfo, prompt),
            ReparentSelection rs => new
            {
                kind = "ReparentSelection",
                originCard,
                minReparented = rs.minReparentedOptions,
                maxReparented = rs.maxReparentedOptions,
                maxTargets = rs.maxTargets,
                maxRecvPerTarget = rs.maxRecvPerTarget,
                attachType = rs.attachType.ToString(),
                fromParents = rs.fromParents.Count > 0 ? rs.fromParents.Select(id => DescribeEntity(board, id, matchId)).ToList() : null,
                toParents = rs.toParents.Select(id => DescribeEntity(board, id, matchId)).ToList(),
                reparentOptions = rs.reparentOptions.Select((o, i) =>
                {
                    var resolvedName = ResolveSelectionCardInfo(board, activeOp, null, null, o.entityID)?.CardName;
                    var fallbackName = (board.GetEntityByID(o.entityID) as CardEntity)?.cardName;
                    var cardName = !string.IsNullOrWhiteSpace(resolvedName)
                        ? resolvedName
                        : (!string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : ShortIdRegistry.ToEntityShortId(matchId, o.entityID));
                    return new
                    {
                        index = i,
                        entityId = ShortIdRegistry.ToEntityShortId(matchId, o.entityID),
                        cardName,
                        prevPos = o.prevPos.ToString()
                    };
                }).ToList()
            },
            DamageSelection ds => new
            {
                kind = "DamageSelection",
                originCard,
                minSourceSelectionCount = ds.minSourceSelectionCount,
                maxSourceSelectionCount = ds.maxSourceSelectionCount,
                minTargetSelectionCount = ds.minTargetSelectionCount,
                maxTargetSelectionCount = ds.maxTargetSelectionCount,
                minMovableDamageTotal = ds.minMovableDamageTotal,
                maxMovableDamageTotal = ds.maxMovableDamageTotal,
                minSendDamageSingle = ds.minSendDamageSingle,
                maxSendDamageSingle = ds.maxSendDamageSingle,
                minRecvDamageSingle = ds.minRecvDamageSingle,
                maxRecvDamageSingle = ds.maxRecvDamageSingle,
                minDamageIncrement = ds.minDamageIncrement,
                maxDamageIncrement = ds.maxDamageIncrement,
                fromEntities = ds.fromDamageSelections.Select(f => DescribeEntity(board, f.entityID, matchId)).ToList(),
                toEntities = ds.toDamageSelections.Select(t => DescribeEntity(board, t.entityID, matchId)).ToList(),
                targets = ds.finalDamageSelections.Select(f => new
                {
                    entityId = ShortIdRegistry.ToEntityShortId(matchId, f.entityID),
                    cardName = (board.GetEntityByID(f.entityID) as CardEntity)?.cardName,
                    currentDamageCounters = f.currentDamageCounters
                }).ToList()
            },
            _ => new { kind = vs.GetType().Name, originCard }
        };

        return new
        {
            selectionId = sel.selectionID,
            originCard,
            prompt,
            selectionTime = sel.selectionTime,
            details
        };
    }

    private static object SerializeEntitySelection(InputRequestOperation? activeOp, EntitySelection es, MatchBoard board, string? originCard, string? matchId, StateInformation? stateInfo = null, string? resolvedPrompt = null)
    {
        stateInfo ??= new StateInformation { isGameActive = true };
        bool revealOnly = es.totalMaxAmount == 0;

        if (revealOnly)
        {
            var revealedCards = (es.allOptions ?? new List<CardAddress>())
                .Select(o => DescribeSelectionAddress(board, activeOp, es, o, o.entityID, matchId))
                .ToList();

            return new
            {
                kind = "EntitySelection",
                originCard,
                revealOnly = true,
                totalMinAmount = es.totalMinAmount,
                totalMaxAmount = es.totalMaxAmount,
                revealedCards
            };
        }

        var allValidIds = new HashSet<string>(StringComparer.Ordinal);
        var availableGroups = new List<object>();
        var currentMatch = SafeGetMatchManager()?.currentMatch;
        bool hasSelfBenchContext = currentMatch is not null;
        bool isP1 = currentMatch?.isPlayer1 ?? false;
        bool selfHasActive = hasSelfBenchContext && (isP1 ? board.p1Active : board.p2Active) is not null;
        string selfBenchPos = isP1 ? nameof(BoardPos.Player1Bench) : nameof(BoardPos.Player2Bench);
        int validOptionCount = 0;
        bool allValidAreSelfBench = hasSelfBenchContext && !selfHasActive;

        for (int gi = 0; gi < es.selectionGroups.Count; gi++)
        {
            var g = es.selectionGroups[gi];
            var tagsInGroup = new HashSet<string>(StringComparer.Ordinal);
            var cards = new List<object>();

            // Collapse non-board cards (Deck/Hand/Discard/Prize/LostZone) by (logicSourceID, pos)
            var collapsedOrder = new List<(string key, string cardName, string cardSourceId, string pos, string tag, List<string> entityIds)>();
            var collapsedMap = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var opt in g.validOptions)
            {
                allValidIds.Add(opt.entityID);
                var shortEntityId = ShortIdRegistry.ToEntityShortId(matchId, opt.entityID);
                var info = ResolveSelectionCardInfo(board, activeOp, es, opt.cardAddress, opt.entityID);
                if (info is null)
                {
                    allValidAreSelfBench = false;
                    var ent = board.GetEntityByID(opt.entityID);
                    cards.Add(new { entityId = shortEntityId, type = ent?.GetType().Name ?? "Unknown" });
                    continue;
                }

                tagsInGroup.Add(info.Tag);

                var isBoardPokemon =
                    info.Pos == nameof(BoardPos.Player1Active) || info.Pos == nameof(BoardPos.Player2Active) ||
                    info.Pos == nameof(BoardPos.Player1Bench) || info.Pos == nameof(BoardPos.Player2Bench);

                if (isBoardPokemon && info.Entity is not null)
                {
                    validOptionCount++;
                    if (allValidAreSelfBench && info.Pos != selfBenchPos)
                    {
                        allValidAreSelfBench = false;
                    }
                    var dmg = info.Entity.damageCounters * 10;
                    var pokeCardInfo = TryGetCardInfo(SafeGetMatchManager(), info.Entity.entityID);
                    cards.Add(new
                    {
                        entityId = shortEntityId,
                        cardSourceId = info.CardSourceId,
                        cardName = info.CardName,
                        pos = info.Pos,
                        tag = info.Tag,
                        hp = GetEffectiveHp(info.Entity, stateInfo, pokeCardInfo),
                        damage = dmg > 0 ? (int?)dmg : null
                    });
                }
                else
                {
                    validOptionCount++;
                    allValidAreSelfBench = false;
                    var key = $"{info.LogicId}|{info.Pos}";
                    if (collapsedMap.TryGetValue(key, out var idx))
                    {
                        collapsedOrder[idx].entityIds.Add(shortEntityId);
                    }
                    else
                    {
                        collapsedMap[key] = collapsedOrder.Count;
                        collapsedOrder.Add((key, info.CardName, info.CardSourceId, info.Pos, info.Tag, new List<string> { shortEntityId }));
                    }
                }
            }

            foreach (var item in collapsedOrder)
            {
                cards.Add(new
                {
                    cardName = item.cardName,
                    cardSourceId = item.cardSourceId,
                    pos = item.pos,
                    tag = item.tag,
                    count = item.entityIds.Count,
                    entityIds = item.entityIds
                });
            }

            object? groupTag = tagsInGroup.Count switch
            {
                0 => null,
                1 => tagsInGroup.First(),
                _ => tagsInGroup.ToList()
            };

            availableGroups.Add(new
            {
                groupIndex = gi,
                groupTag,
                minAmount = g.minAmount,
                maxAmount = g.maxAmount,
                availableTotal = g.validOptions.Count,
                cards
            });
        }

        // Build unavailable aligned object: { unavailableTotal, cards }
        var unavailOrder = new List<(string cardName, string cardSourceId, int count)>();
        var unavailMap = new Dictionary<string, int>(StringComparer.Ordinal);
        int unavailTotal = 0;

        foreach (var opt in es.allOptions ?? new List<CardAddress>())
        {
            if (allValidIds.Contains(opt.entityID)) continue;
            unavailTotal++;

            var info = ResolveSelectionCardInfo(board, activeOp, es, opt, opt.entityID);
            if (info is not null)
            {
                if (unavailMap.TryGetValue(info.LogicId, out var idx))
                {
                    var cur = unavailOrder[idx];
                    unavailOrder[idx] = (cur.cardName, cur.cardSourceId, cur.count + 1);
                }
                else
                {
                    unavailMap[info.LogicId] = unavailOrder.Count;
                    unavailOrder.Add((info.CardName, info.CardSourceId, 1));
                }
            }
        }

        var unavailCards = unavailOrder
            .Select(x => new { cardName = x.cardName, count = x.count })
            .ToList();

        string? inferredPrompt = string.IsNullOrWhiteSpace(resolvedPrompt) &&
                                 originCard is null &&
                                 allValidAreSelfBench &&
                                 validOptionCount > 0
            ? "Choose a new Active Pokémon"
            : null;

        return new
        {
            kind = "EntitySelection",
            originCard,
            prompt = inferredPrompt,
            totalMinAmount = es.totalMinAmount,
            totalMaxAmount = es.totalMaxAmount,
            available = availableGroups,
            unavailable = unavailTotal > 0 ? new
            {
                unavailableTotal = unavailTotal,
                cards = unavailCards
            } : null
        };
    }

    private sealed class ResolvedCardInfo
    {
        public CardEntity? Entity { get; set; }
        public string CardName { get; set; } = string.Empty;
        public string CardSourceId { get; set; } = string.Empty;
        public string LogicId { get; set; } = string.Empty;
        public string Pos { get; set; } = "Unknown";
        public string Tag { get; set; } = "Card";
    }

    private static object DescribeSelectionAddress(MatchBoard board, InputRequestOperation? activeOp, EntitySelection? es, CardAddress? addr, string entityId, string? matchId)
    {
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, entityId);
        var info = ResolveSelectionCardInfo(board, activeOp, es, addr, entityId);
        if (info is not null)
        {
            return new
            {
                entityId = shortId,
                cardSourceId = info.CardSourceId,
                cardName = info.CardName,
                pos = info.Pos,
                tag = info.Tag
            };
        }
        var ent = board.GetEntityByID(entityId);
        return new { entityId = shortId, type = ent?.GetType().Name ?? "Unknown" };
    }

    private static bool IsNonPrivateCard(CardEntity? ce) =>
        ce is not null &&
        !string.Equals(ce.entityID, "PRIVATE", StringComparison.Ordinal) &&
        !string.IsNullOrEmpty(ce.cardSourceID);

    private static ResolvedCardInfo? ResolveSelectionCardInfo(
        MatchBoard board,
        InputRequestOperation? activeOp,
        EntitySelection? es,
        CardAddress? addr,
        string entityId)
    {
        CardEntity? found = null;

        if (!string.IsNullOrEmpty(entityId) && board.GetEntityByID(entityId) is CardEntity ce1 && IsNonPrivateCard(ce1))
        {
            found = ce1;
        }

        if (found is null && !string.IsNullOrEmpty(entityId))
        {
            var updated = GameReflect.GetOperation(activeOp)?.updatedEntities;
            if (updated is not null)
            {
                foreach (var ent in updated)
                {
                    if (ent is CardEntity ceUpd && string.Equals(ceUpd.entityID, entityId, StringComparison.Ordinal) && IsNonPrivateCard(ceUpd))
                    {
                        found = ceUpd;
                        break;
                    }
                }
            }
        }

        if (found is null && es?.allValidEntities is not null && !string.IsNullOrEmpty(entityId))
        {
            foreach (var ent in es.allValidEntities)
            {
                if (ent is CardEntity ce2 && string.Equals(ce2.entityID, entityId, StringComparison.Ordinal) && IsNonPrivateCard(ce2))
                {
                    found = ce2;
                    break;
                }
            }
        }

        if (found is null && !string.IsNullOrEmpty(entityId))
        {
            List<CardEntity>?[] zoneLists =
            {
                board.p1Deck, board.p2Deck,
                board.p1Hand, board.p2Hand,
                board.p1Discard, board.p2Discard,
                board.p1Prize, board.p2Prize,
                board.p1LostZone, board.p2LostZone
            };

            foreach (var zl in zoneLists)
            {
                if (zl is null) continue;
                foreach (var c in zl)
                {
                    if (string.Equals(c.entityID, entityId, StringComparison.Ordinal) && IsNonPrivateCard(c))
                    {
                        found = c;
                        break;
                    }
                }
                if (found is not null) break;
            }
        }

        if (found is null && addr is not null)
        {
            var zoneList = addr.pos switch
            {
                BoardPos.Player1Deck => board.p1Deck,
                BoardPos.Player2Deck => board.p2Deck,
                BoardPos.Player1Hand => board.p1Hand,
                BoardPos.Player2Hand => board.p2Hand,
                BoardPos.Player1Discard => board.p1Discard,
                BoardPos.Player2Discard => board.p2Discard,
                BoardPos.Player1Prize => board.p1Prize,
                BoardPos.Player2Prize => board.p2Prize,
                BoardPos.Player1LostZone => board.p1LostZone,
                BoardPos.Player2LostZone => board.p2LostZone,
                _ => null
            };
            if (zoneList is not null && addr.index >= 0 && addr.index < zoneList.Count)
            {
                var cand = zoneList[addr.index];
                if (IsNonPrivateCard(cand))
                {
                    found = cand;
                }
            }
        }

        if (found is not null)
        {
            var logicId = found.cardSource?.logicSourceID;
            if (string.IsNullOrWhiteSpace(logicId)) logicId = found.cardSourceID;
            return new ResolvedCardInfo
            {
                Entity = found,
                CardName = found.cardName ?? string.Empty,
                CardSourceId = found.cardSourceID ?? string.Empty,
                LogicId = logicId ?? string.Empty,
                Pos = addr is not null && addr.pos != BoardPos.NONE ? addr.pos.ToString() : found.currentGamePos.ToString(),
                Tag = CardInfoService.GetCardTag(found)
            };
        }

        // Fallback via MatchManager knownCards / TryGetCardIDFromEntityID
        try
        {
            var mm = SafeGetMatchManager();
            if (mm is not null && !string.IsNullOrEmpty(entityId))
            {
                string cid = string.Empty;
                string cname = string.Empty;
                bool hasId = mm.TryGetCardIDFromEntityID(entityId, out cid);
                bool hasName = mm.TryGetCardNameFromEntityID(entityId, out cname, false);

                if (hasId || hasName)
                {
                    if (string.IsNullOrWhiteSpace(cname) && !string.IsNullOrWhiteSpace(cid))
                    {
                        cname = CardInfoService.GetCardNameBySourceId(cid);
                    }
                    var tag = !string.IsNullOrWhiteSpace(cid) ? CardInfoService.GetCardTagBySourceId(cid) : "Card";
                    return new ResolvedCardInfo
                    {
                        Entity = null,
                        CardName = cname ?? string.Empty,
                        CardSourceId = cid ?? string.Empty,
                        LogicId = !string.IsNullOrWhiteSpace(cid) ? cid : entityId,
                        Pos = addr is not null ? addr.pos.ToString() : "Unknown",
                        Tag = tag
                    };
                }
            }
        }
        catch
        {
            // ignore MatchManager fallback errors
        }

        return null;
    }

    private static object DescribeEntityCompact(MatchBoard board, string entityId)
    {
        var ent = board.GetEntityByID(entityId);
        if (ent is CardEntity ce)
        {
            return new
            {
                entityId = ce.entityID,
                cardSourceId = ce.cardSourceID,
                cardName = ce.cardName,
                pos = ce.currentGamePos.ToString(),
                tag = CardInfoService.GetCardTag(ce)
            };
        }
        return new { entityId, type = ent?.GetType().Name ?? "Unknown" };
    }

    private static object DescribeEntity(MatchBoard board, string entityId, string? matchId)
    {
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, entityId);
        var ent = board.GetEntityByID(entityId);
        if (ent is CardEntity ce)
        {
            var dmg = ce.damageCounters * 10;
            var cardInfo = TryGetCardInfo(SafeGetMatchManager(), ce.entityID);
            return new
            {
                entityId = shortId,
                cardName = ce.cardName,
                cardSourceId = ce.cardSourceID,
                pos = ce.currentGamePos.ToString(),
                damage = dmg > 0 ? (int?)dmg : null,
                hp = GetEffectiveHp(ce, new StateInformation { isGameActive = true }, cardInfo),
                types = ce.baseCardType?.Select(t => CardInfoService.ToShortTypeCode(t.ToString())).ToList() ?? new List<string>()
            };
        }
        return new { entityId = shortId, type = ent?.GetType().Name ?? "Unknown" };
    }

    public static CardInfo? TryGetCardInfo(MatchManager? mm, string? entityId)
    {
        if (mm is null || string.IsNullOrEmpty(entityId)) return null;
        try
        {
            return mm.TryGetRegisteredPublicCard(entityId, out var card3d) ? card3d?.cardInfo : null;
        }
        catch
        {
            return null;
        }
    }

    private static int GetEffectiveHp(CardEntity ce, StateInformation stateInfo, CardInfo? cardInfo = null)
    {
        if (cardInfo is not null && cardInfo.totalHP > 0)
        {
            return cardInfo.totalHP;
        }
        try
        {
            stateInfo.isGameActive = true;
            var total = ce.GetTotalHP(stateInfo);
            if (total > 0) return total;
        }
        catch { }
        return ce.cardSource?.hp ?? 0;
    }

    private static int GetEffectiveRetreatCost(CardEntity ce, StateInformation stateInfo, CardInfo? cardInfo = null)
    {
        if (cardInfo is not null && !cardInfo.hideRetreat && cardInfo.retreatCost >= 0)
        {
            return cardInfo.retreatCost;
        }
        try
        {
            stateInfo.isGameActive = true;
            return ce.GetRetreatCost(stateInfo);
        }
        catch
        {
            return ce.cardSource?.retreatCost ?? 0;
        }
    }

    public static string? FormatAttackPreviewDamage(CardInfo? cardInfo, MatchAction? action, string? printedDmg)
    {
        if (cardInfo?.actionOutcomes is null || action is null) return null;
        var srcId = action.actionSourceID;
        if (string.IsNullOrEmpty(srcId) || !cardInfo.actionOutcomes.TryGetValue(srcId, out var outcomes) || outcomes is null || outcomes.Count == 0)
        {
            return null;
        }

        int minVal = int.MaxValue;
        int maxVal = int.MinValue;
        bool anyFlipUntil = false;
        bool hasAny = false;

        foreach (var o in outcomes)
        {
            if (o is null || !o.finished || o.finalDamage is null) continue;
            hasAny = true;
            int val = o.finalDamage.value;
            if (val < minVal) minVal = val;
            if (val > maxVal) maxVal = val;
            if (o.flipUntil) anyFlipUntil = true;
        }

        if (!hasAny) return null;

        bool hasVarSymbol = !string.IsNullOrEmpty(printedDmg) &&
                            (printedDmg.Contains('+') || printedDmg.Contains('x') || printedDmg.Contains('×') || printedDmg.Contains('-'));

        string preview;
        if (anyFlipUntil && (hasVarSymbol || maxVal > minVal))
        {
            preview = $"{minVal}+";
        }
        else if (minVal == maxVal)
        {
            preview = minVal.ToString();
        }
        else
        {
            preview = $"{minVal}~{maxVal}";
        }

        if (string.IsNullOrEmpty(printedDmg) && minVal == 0 && maxVal == 0) return null;
        if (string.Equals(preview, printedDmg, StringComparison.Ordinal)) return null;
        return preview;
    }

    private static string NormalizeEffectType(string rawType)
    {
        const string prefix = "MatchLogic.";
        return rawType.StartsWith(prefix, StringComparison.Ordinal)
            ? rawType.Substring(prefix.Length)
            : rawType;
    }

    private static bool IsCosmeticEffectType(string shortType) =>
        shortType is "VFXEffect" or "PassiveVisualEffect" or "EvolveEffects";

    private static List<string> SerializeEntityEffects(
        MatchBoard board,
        MatchEntity? entity,
        StateInformation stateInfo,
        IEnumerable<AppliedStatusEffect>? posEffects = null,
        IEnumerable<AppliedStatusEffect>? negEffects = null)
    {
        var result = new List<string>();
        if (entity is null) return result;

        var seen = new HashSet<(string type, string source, int val, int tag)>();

        void AddEffect(AppliedStatusEffect e, string? polarity)
        {
            var t = NormalizeEffectType(e.statusEffect.ToString());
            if (IsCosmeticEffectType(t)) return;
            var src = string.IsNullOrWhiteSpace(e.actionName) ? string.Empty : e.actionName.Trim();
            int tagInt = e.statusEffect is SpecialConditionEffect sceForTag ? (int)sceForTag.effectTag : 0;
            if (!seen.Add((t, src, e.intVal, tagInt))) return;

            string? valPart = null;
            if (e.statusEffect is SpecialConditionEffect sce)
            {
                var condLabel = sce.effectTag switch
                {
                    SpecialConditionEffect.EffectTag.Poison => "Poisoned",
                    SpecialConditionEffect.EffectTag.Burn => "Burned",
                    SpecialConditionEffect.EffectTag.Paralyze => "Paralyzed",
                    SpecialConditionEffect.EffectTag.Confuse => "Confused",
                    SpecialConditionEffect.EffectTag.Sleep => "Asleep",
                    _ => null
                };
                if (condLabel is not null)
                {
                    bool hasDamageCounters = sce.effectTag is SpecialConditionEffect.EffectTag.Poison
                        or SpecialConditionEffect.EffectTag.Burn
                        or SpecialConditionEffect.EffectTag.Confuse;
                    valPart = hasDamageCounters && e.intVal > 0
                        ? $"{condLabel} {e.intVal * 10}"
                        : condLabel;
                }
                else if (e.intVal != 0)
                {
                    valPart = Math.Abs(e.intVal).ToString();
                }
            }
            else if (e.intVal != 0)
            {
                valPart = Math.Abs(e.intVal).ToString();
            }

            var body = !string.IsNullOrWhiteSpace(src) ? $"{src}: {t}" : t;
            var text = !string.IsNullOrEmpty(polarity) ? $"{polarity} {body}" : body;
            if (valPart is not null) text = $"{text} {valPart}";

            var dur = e.remainingDuration.ToString();
            if (!string.IsNullOrWhiteSpace(dur) && !string.Equals(dur, "UntilCanceled", StringComparison.Ordinal))
            {
                text = $"{text} ({dur})";
            }
            result.Add(text);
        }

        void AddClassifiedEffects(IEnumerable<AppliedStatusEffect>? list, string polarity)
        {
            if (list is null) return;
            foreach (var e in list)
            {
                if (e is null) continue;
                if (!e.effectEnabled && e.statusEffect == default && string.IsNullOrWhiteSpace(e.actionName)) continue;
                AddEffect(e, polarity);
            }
        }

        try
        {
            AddClassifiedEffects(posEffects, "[P]");
            AddClassifiedEffects(negEffects, "[N]");
        }
        catch
        {
            // ignore CardInfo/PlayerInfo status effect lookup failures
        }

        try
        {
            var effects = board.GetAppliedOrVisualStatusEffects(entity, stateInfo);
            if (effects is not null)
            {
                foreach (var e in effects)
                {
                    if (e is null || !e.effectEnabled) continue;
                    string? polarity = e.statusEffect?.forcePositive == true
                        ? "[P]"
                        : (e.statusEffect?.forceNegative == true ? "[N]" : null);
                    AddEffect(e, polarity);
                }
            }
        }
        catch
        {
            // ignore status effect lookup failures
        }

        return result;
    }

    private static object SerializePokemon(CardEntity ce, MatchBoard board, StateInformation stateInfo, string matchId, bool isSelf, bool isActive = false, MatchManager? mm = null)
    {
        var cardInfo = TryGetCardInfo(mm, ce.entityID);
        var baseHp = ce.cardSource?.hp ?? 0;
        var hp = GetEffectiveHp(ce, stateInfo, cardInfo);
        var dmg = ce.damageCounters * 10;

        string? weakness = null;
        if (ce.cardSource?.weakness is { Count: > 0 } && ce.cardSource.weaknessAmt > 0)
        {
            var wTypes = string.Join("/", ce.cardSource.weakness.Select(t => CardInfoService.ToShortTypeCode(t.ToString())));
            weakness = $"{wTypes}*{ce.cardSource.weaknessAmt}";
        }

        string? resistance = null;
        if (ce.cardSource?.resistance is { Count: > 0 } && ce.cardSource.resistanceAmt > 0)
        {
            var rTypes = string.Join("/", ce.cardSource.resistance.Select(t => CardInfoService.ToShortTypeCode(t.ToString())));
            resistance = $"{rTypes}-{ce.cardSource.resistanceAmt}";
        }

        var baseRetreatCost = ce.cardSource?.retreatCost ?? 0;
        var retreatCost = GetEffectiveRetreatCost(ce, stateInfo, cardInfo);

        var energy = (ce.attachedEnergy ?? new List<CardEntity>()).Select(CardInfoService.FormatEnergyToken).ToList();
        var tools = (ce.attachedTools ?? new List<CardEntity>()).Select(t => t.cardName).ToList();
        var effects = SerializeEntityEffects(board, ce, stateInfo, cardInfo?.posStatusEffects, cardInfo?.negsStatusEffects);
        var actions = SerializePokemonActions(ce, stateInfo, matchId, isSelf, (isSelf && isActive) ? cardInfo : null);

        return new
        {
            entityId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID),
            cardSourceId = ce.cardSourceID,
            cardName = ce.cardName,
            stage = ce.cardSource?.cardStage.ToString(),
            types = ce.baseCardType?.Select(t => CardInfoService.ToShortTypeCode(t.ToString())).ToList() ?? new List<string>(),
            hp,
            baseHp = hp != baseHp ? (int?)baseHp : null,
            damage = dmg > 0 ? (int?)dmg : null,
            weakness,
            resistance,
            retreatCost,
            baseRetreatCost = retreatCost != baseRetreatCost ? (int?)baseRetreatCost : null,
            energy = energy.Count > 0 ? energy : null,
            tools = tools.Count > 0 ? tools : null,
            effects = effects.Count > 0 ? effects : null,
            actions = actions.Count > 0 ? actions : null
        };
    }

    private static List<string> SerializePokemonActions(CardEntity ce, StateInformation stateInfo, string matchId, bool isSelf, CardInfo? activeCardInfo = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddAction(string kind, string actionName, string? actionGuid, ActionType actionType, string? energyCost, MatchAction? rawAction = null)
        {
            if (string.IsNullOrWhiteSpace(actionName)) return;
            var key = !string.IsNullOrEmpty(actionGuid) ? actionGuid : $"{kind}:{actionName}";
            if (!seen.Add(key)) return;

            var (dmg, hasEffect) = CardInfoService.LookupActionMeta(ce, actionName);
            var shortActionGuid = isSelf ? ShortIdRegistry.ToActionShortId(matchId, actionGuid) : null;
            if (string.IsNullOrEmpty(shortActionGuid)) shortActionGuid = null;

            if (actionType == ActionType.Attack)
            {
                var parts = new List<string> { actionName };
                if (!string.IsNullOrEmpty(energyCost)) parts.Add(energyCost);
                if (!string.IsNullOrEmpty(dmg))
                {
                    parts.Add(hasEffect ? $"{dmg}*" : dmg);
                }
                else if (hasEffect)
                {
                    parts[parts.Count - 1] += "*";
                }
                var preview = FormatAttackPreviewDamage(activeCardInfo, rawAction, dmg);
                if (!string.IsNullOrEmpty(preview))
                {
                    parts.Add($"(->{preview})");
                }
                if (shortActionGuid is not null) parts.Add($"[{shortActionGuid}]");
                result.Add(string.Join(" ", parts));
            }
            else
            {
                var cleanName = actionName;
                foreach (var pfx in new[] { "[Ability] ", "[Passive] ", "[Triggered] " })
                {
                    if (cleanName.StartsWith(pfx, StringComparison.Ordinal))
                    {
                        cleanName = cleanName.Substring(pfx.Length);
                        break;
                    }
                }
                cleanName = cleanName.Trim();
                if (string.IsNullOrEmpty(cleanName) || string.Equals(cleanName, "<empty>", StringComparison.OrdinalIgnoreCase)) return;

                var label = kind switch
                {
                    "PassiveAbility" => $"[Passive] {cleanName}",
                    "TriggeredAbility" => $"[Triggered] {cleanName}",
                    _ => $"[Ability] {cleanName}"
                };

                if (kind == "Ability" && shortActionGuid is not null)
                {
                    label = $"{label} [{shortActionGuid}]";
                }
                result.Add(label);
            }
        }

        try
        {
            var uses = ce.GetUseActions(false);
            if (uses is not null)
            {
                foreach (var a in uses)
                {
                    AddAction(a.actionType == ActionType.Attack ? "Attack" : "Ability", a.actionName, a.actionGuid, a.actionType, (a as CardAction)?.energyCost, a);
                }
            }
        }
        catch { }

        try
        {
            var passives = ce.GetPassiveActions(true);
            if (passives is not null)
            {
                foreach (var a in passives)
                {
                    AddAction("PassiveAbility", a.EffectName, a.actionGuid, a.actionType, null);
                }
            }
        }
        catch { }

        try
        {
            var triggered = ce.GetTriggeredActions(true, stateInfo);
            if (triggered is not null)
            {
                foreach (var a in triggered)
                {
                    AddAction("TriggeredAbility", a.actionName, a.actionGuid, a.actionType, null);
                }
            }
        }
        catch { }

        return result;
    }

    private static Dictionary<string, int>? AggregateCardCounts(List<CardEntity>? cards)
    {
        if (cards is null || cards.Count == 0) return null;
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in cards)
        {
            var name = !string.IsNullOrWhiteSpace(c.cardName) ? c.cardName : c.cardSourceID;
            dict[name] = dict.TryGetValue(name, out var cur) ? cur + 1 : 1;
        }
        return dict;
    }

    private static string SerializeCardDetailed(CardEntity ce, string matchId)
    {
        bool isPokemon = ce.cardSource?.cardFormat == CardFormat.Pokemon ||
                         (ce.cardSource?.cardStage is CardStage st && st != CardStage.NONE) ||
                         CardInfoService.TryGetCardRow(ce.cardSourceID)?.IsPokemonCard() == true;
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID);
        var name = !string.IsNullOrWhiteSpace(ce.cardName) ? ce.cardName : ce.cardSourceID;
        return isPokemon && !string.IsNullOrWhiteSpace(ce.cardSourceID)
            ? $"{shortId}:{name} [{ce.cardSourceID}]"
            : $"{shortId}:{name}";
    }

    private static object SerializeCardBrief(CardEntity ce, string matchId) => new
    {
        entityId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID),
        cardSourceId = ce.cardSourceID,
        cardName = ce.cardName
    };

    internal static MatchManager? SafeGetMatchManager()
    {
        try
        {
            return MatchManager.GetInstanceFromScene();
        }
        catch
        {
            return null;
        }
    }
}
