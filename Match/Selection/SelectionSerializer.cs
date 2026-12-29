using System.Text.RegularExpressions;
using MatchLogic;
using Quaxly.McpBridge.Cards;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.State;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.Selection;

internal static class SelectionSerializer
{
    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceCollapseRegex = new(@"\s+", RegexOptions.Compiled);

    private sealed class ResolvedCardInfo
    {
        public CardEntity? Entity { get; set; }
        public string CardName { get; set; } = string.Empty;
        public string CardSourceId { get; set; } = string.Empty;
        public string LogicId { get; set; } = string.Empty;
        public string Pos { get; set; } = "Unknown";
        public string Tag { get; set; } = "Card";
    }

    public static SelectionPayload SerializeMulliganConfirm() => new()
    {
        selectionId = SelectionTracker.MulliganSelectionId,
        originCardEntityId = null,
        originCard = null,
        originActionRefId = null,
        selectionTime = 30,
        details = new SelectionDetails
        {
            kind = "MulliganConfirm",
            mode = SelectionTracker.ActiveMulliganMode,
            options = new[] { new IndexedOption { index = 0, text = "Done" } }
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

    private static SelectionDetails SerializeActionSelection(
        ActionSelection act,
        MatchBoard board,
        string? originCardEntityId,
        string? originCard,
        string? matchId)
    {
        var mm = ClientContext.SafeGetMatchManager();
        var originCardInfo = EntityHelper.TryGetCardInfo(mm, originCardEntityId);
        return new SelectionDetails
        {
            kind = "ActionSelection",
            options = act.options.Select((opt, idx) =>
            {
                var action = board.GetActionByGUID(opt.actionGUID);
                var parentCe = board.GetEntityByID(opt.parentEntityID) as CardEntity;
                var (printedDmg, _) = parentCe is not null
                    ? EntityHelper.LookupActionMeta(parentCe, action?.actionName)
                    : (null, false);
                var previewDamage =
                    PokemonSerializer.FormatAttackPreviewDamage(originCardInfo, action, printedDmg) ??
                    PokemonSerializer.FormatAttackPreviewDamage(EntityHelper.TryGetCardInfo(mm, opt.parentEntityID), action, printedDmg);
                return new ActionSelectionOption
                {
                    index = idx,
                    actionGuid = ShortIdRegistry.ToActionShortId(matchId, opt.actionGUID),
                    actionName = action?.actionName ?? opt.actionGUID,
                    parentEntityId = ShortIdRegistry.ToEntityShortId(matchId, opt.parentEntityID),
                    damage = printedDmg,
                    previewDamage = previewDamage,
                    isSelectable = opt.isSelectable
                };
            }).ToList()
        };
    }

    public static SelectionPayload? SerializeSelection(PlayerSelection sel, MatchBoard board, InputRequestOperation? activeOp = null, string? matchId = null, StateInformation? stateInfo = null)
    {
        var vs = sel.variableSelection;
        if (vs is null) return null;

        var originCard = board.GetEntityByID(sel.originCardEntityID) is CardEntity originCe
            ? originCe.cardName
            : null;
        var prompt = ResolveSelectionPrompt(vs);

        SelectionDetails details = vs switch
        {
            TextSelection ts => new SelectionDetails
            {
                kind = "TextSelection",
                selectionType = ts.selectionType.ToString(),
                options = ts.options.Select((opt, idx) => new IndexedOption { index = idx, text = opt }).ToList()
            },
            ActionSelection act => SerializeActionSelection(act, board, sel.originCardEntityID, originCard, matchId),
            EntitySelection es => SerializeEntitySelection(activeOp, es, board, originCard, matchId, stateInfo, prompt),
            ReparentSelection rs => new SelectionDetails
            {
                kind = "ReparentSelection",
                minReparented = rs.minReparentedOptions,
                maxReparented = rs.maxReparentedOptions,
                maxTargets = rs.maxTargets,
                maxRecvPerTarget = rs.maxRecvPerTarget,
                attachType = rs.attachType.ToString(),
                fromParents = rs.fromParents.Count > 0 ? rs.fromParents.Select(id => EntityHelper.DescribeEntity(board, id, matchId)).ToList() : null,
                toParents = rs.toParents.Select(id => EntityHelper.DescribeEntity(board, id, matchId)).ToList(),
                reparentOptions = rs.reparentOptions.Select((o, i) =>
                {
                    var resolvedName = ResolveSelectionCardInfo(board, activeOp, null, null, o.entityID)?.CardName;
                    var fallbackName = (board.GetEntityByID(o.entityID) as CardEntity)?.cardName;
                    var cardName = !string.IsNullOrWhiteSpace(resolvedName)
                        ? resolvedName
                        : (!string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : ShortIdRegistry.ToEntityShortId(matchId, o.entityID));
                    return new ReparentOptionItem
                    {
                        index = i,
                        entityId = ShortIdRegistry.ToEntityShortId(matchId, o.entityID),
                        cardName = cardName,
                        prevPos = o.prevPos.ToString()
                    };
                }).ToList()
            },
            DamageSelection ds => new SelectionDetails
            {
                kind = "DamageSelection",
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
                fromEntities = ds.fromDamageSelections.Select(f => EntityHelper.DescribeEntity(board, f.entityID, matchId)).ToList(),
                toEntities = ds.toDamageSelections.Select(t => EntityHelper.DescribeEntity(board, t.entityID, matchId)).ToList(),
                targets = ds.finalDamageSelections.Select(f => new DamageTargetItem
                {
                    entityId = ShortIdRegistry.ToEntityShortId(matchId, f.entityID),
                    cardName = (board.GetEntityByID(f.entityID) as CardEntity)?.cardName,
                    currentDamageCounters = f.currentDamageCounters
                }).ToList()
            },
            _ => new SelectionDetails { kind = vs.GetType().Name }
        };

        return new SelectionPayload
        {
            selectionId = sel.selectionID,
            originCard = originCard,
            prompt = prompt,
            selectionTime = sel.selectionTime,
            details = details
        };
    }

    private static SelectionDetails SerializeEntitySelection(InputRequestOperation? activeOp, EntitySelection es, MatchBoard board, string? originCard, string? matchId, StateInformation? stateInfo = null, string? resolvedPrompt = null)
    {
        stateInfo ??= new StateInformation { isGameActive = true };
        bool revealOnly = es.totalMaxAmount == 0;

        if (revealOnly)
        {
            var revealedCards = (es.allOptions ?? new List<CardAddress>())
                .Select(o => DescribeSelectionAddress(board, activeOp, es, o, o.entityID, matchId))
                .ToList();

            return new SelectionDetails
            {
                kind = "EntitySelection",
                revealOnly = true,
                totalMinAmount = es.totalMinAmount,
                totalMaxAmount = es.totalMaxAmount,
                revealedCards = revealedCards
            };
        }

        var allValidIds = new HashSet<string>(StringComparer.Ordinal);
        var availableGroups = new List<EntitySelectionGroup>();
        var currentMatch = ClientContext.SafeGetMatchManager()?.currentMatch;
        bool hasSelfBenchContext = currentMatch is not null;
        bool isP1 = currentMatch?.isPlayer1 ?? false;
        bool selfHasActive = hasSelfBenchContext && (isP1 ? board.p1Active : board.p2Active) is not null;
        string selfBenchPos = isP1 ? nameof(BoardPos.Player1Bench) : nameof(BoardPos.Player2Bench);
        int validOptionCount = 0;
        bool allValidAreSelfBench = hasSelfBenchContext && !selfHasActive;
        bool includesHiddenZone = false;

        for (int gi = 0; gi < es.selectionGroups.Count; gi++)
        {
            var g = es.selectionGroups[gi];
            var tagsInGroup = new HashSet<string>(StringComparer.Ordinal);
            var cards = new List<SelectionCardItem>();

            // Collapse non-board cards (Deck/Hand/Discard/Prize/LostZone) by (logicSourceID, pos)
            var collapsedOrder = new List<(string key, string cardName, string cardSourceId, string pos, string tag, List<string> entityIds)>();
            var collapsedMap = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var opt in g.validOptions)
            {
                allValidIds.Add(opt.entityID);
                var shortEntityId = ShortIdRegistry.ToEntityShortId(matchId, opt.entityID);
                var info = ResolveSelectionCardInfo(board, activeOp, es, opt.cardAddress, opt.entityID);
                if (IsHiddenZonePos(info?.Pos ?? opt.cardAddress?.pos.ToString()))
                {
                    includesHiddenZone = true;
                }
                if (info is null)
                {
                    allValidAreSelfBench = false;
                    var ent = board.GetEntityByID(opt.entityID);
                    cards.Add(new SelectionCardItem { entityId = shortEntityId, type = ent?.GetType().Name ?? "Unknown" });
                    continue;
                }

                tagsInGroup.Add(info.Tag);

                var isBoardPos =
                    info.Pos == nameof(BoardPos.Player1Active) || info.Pos == nameof(BoardPos.Player2Active) ||
                    info.Pos == nameof(BoardPos.Player1Bench) || info.Pos == nameof(BoardPos.Player2Bench);
                var isBoardPokemon = isBoardPos && info.Entity is not null && IsPokemonEntity(info.Entity, info.Tag);

                if (isBoardPokemon && info.Entity is not null)
                {
                    validOptionCount++;
                    if (allValidAreSelfBench && info.Pos != selfBenchPos)
                    {
                        allValidAreSelfBench = false;
                    }
                    var dmg = info.Entity.damageCounters * 10;
                    var pokeCardInfo = EntityHelper.TryGetCardInfo(ClientContext.SafeGetMatchManager(), info.Entity.entityID);
                    cards.Add(new SelectionCardItem
                    {
                        entityId = shortEntityId,
                        cardSourceId = info.CardSourceId,
                        cardName = info.CardName,
                        pos = info.Pos,
                        tag = info.Tag,
                        hp = PokemonSerializer.GetEffectiveHp(info.Entity, stateInfo, pokeCardInfo),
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
                cards.Add(new SelectionCardItem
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

            var group = new EntitySelectionGroup
            {
                groupIndex = gi,
                groupTag = groupTag,
                minAmount = g.minAmount,
                maxAmount = g.maxAmount,
                availableTotal = g.validOptions.Count,
                cards = cards
            };
            CompactEntitySelectionGroup(group);
            availableGroups.Add(group);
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
            if (IsHiddenZonePos(info?.Pos ?? opt.pos.ToString()))
            {
                includesHiddenZone = true;
            }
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
            .Select(x => new SelectionCardItem { cardName = x.cardName, count = x.count })
            .ToList();

        string? inferredPrompt = string.IsNullOrWhiteSpace(resolvedPrompt) &&
                                 originCard is null &&
                                 allValidAreSelfBench &&
                                 validOptionCount > 0
            ? "Choose a new Active Pokémon"
            : null;

        return new SelectionDetails
        {
            kind = "EntitySelection",
            prompt = inferredPrompt,
            totalMinAmount = es.totalMinAmount,
            totalMaxAmount = es.totalMaxAmount,
            available = availableGroups,
            unavailable = includesHiddenZone && unavailTotal > 0 ? new UnavailableCardsSummary
            {
                unavailableTotal = unavailTotal,
                cards = unavailCards
            } : null
        };
    }

    internal static bool IsPokemonTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        return !string.Equals(tag, "BasicEnergy", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "SpecialEnergy", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Item", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Supporter", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Tool", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Stadium", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Trainer", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(tag, "Card", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPokemonEntity(CardEntity? entity, string? tag)
    {
        if (entity?.cardSource?.cardFormat is { } fmt && fmt != CardFormat.NONE)
        {
            return fmt == CardFormat.Pokemon;
        }
        return IsPokemonTag(tag);
    }

    internal static bool IsHiddenZonePos(string? pos)
    {
        if (string.IsNullOrWhiteSpace(pos) ||
            string.Equals(pos, "NONE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(pos, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return string.Equals(pos, nameof(BoardPos.Player1Deck), StringComparison.Ordinal) ||
               string.Equals(pos, nameof(BoardPos.Player2Deck), StringComparison.Ordinal) ||
               string.Equals(pos, nameof(BoardPos.Player1Prize), StringComparison.Ordinal) ||
               string.Equals(pos, nameof(BoardPos.Player2Prize), StringComparison.Ordinal);
    }

    internal static void CompactEntitySelectionGroup(EntitySelectionGroup group)
    {
        if (group.cards.Count == 0) return;

        var firstPos = group.cards[0].pos;
        if (!string.IsNullOrEmpty(firstPos) &&
            group.cards.All(c => string.Equals(c.pos, firstPos, StringComparison.Ordinal)))
        {
            group.pos = firstPos;
            foreach (var card in group.cards)
            {
                card.pos = null;
            }
        }

        if (group.groupTag is string singleTag &&
            !string.IsNullOrEmpty(singleTag) &&
            group.cards.All(c => string.Equals(c.tag, singleTag, StringComparison.Ordinal)))
        {
            foreach (var card in group.cards)
            {
                card.tag = null;
            }
        }
    }

    private static SelectionCardItem DescribeSelectionAddress(MatchBoard board, InputRequestOperation? activeOp, EntitySelection? es, CardAddress? addr, string entityId, string? matchId)
    {
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, entityId);
        var info = ResolveSelectionCardInfo(board, activeOp, es, addr, entityId);
        if (info is not null)
        {
            return new SelectionCardItem
            {
                entityId = shortId,
                cardSourceId = info.CardSourceId,
                cardName = info.CardName,
                pos = info.Pos,
                tag = info.Tag
            };
        }
        var ent = board.GetEntityByID(entityId);
        return new SelectionCardItem { entityId = shortId, type = ent?.GetType().Name ?? "Unknown" };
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
                Tag = EntityHelper.GetCardTag(found)
            };
        }

        // Fallback via MatchManager knownCards / TryGetCardIDFromEntityID
        try
        {
            var mm = ClientContext.SafeGetMatchManager();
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
}
