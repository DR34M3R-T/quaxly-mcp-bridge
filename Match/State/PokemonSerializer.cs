using MatchLogic;
using Quaxly.McpBridge.Cards;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.State;

internal static class PokemonSerializer
{
    public static int GetEffectiveHp(CardEntity ce, StateInformation stateInfo, CardInfo? cardInfo = null)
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
        return FormatPreviewDamageRange(minVal, maxVal, anyFlipUntil, printedDmg);
    }

    internal static string? FormatPreviewDamageRange(int minVal, int maxVal, bool anyFlipUntil, string? printedDmg)
    {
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

    public static PokemonSummary SerializePokemon(CardEntity ce, MatchBoard board, StateInformation stateInfo, string matchId, bool isSelf, bool isActive = false, MatchManager? mm = null)
    {
        var cardInfo = EntityHelper.TryGetCardInfo(mm, ce.entityID);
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

        var energy = (ce.attachedEnergy ?? new List<CardEntity>()).Select(EntityHelper.FormatEnergyToken).ToList();
        var tools = (ce.attachedTools ?? new List<CardEntity>()).Select(t => t.cardName).ToList();
        var effects = EntityHelper.SerializeEntityEffects(board, ce, stateInfo, cardInfo?.posStatusEffects, cardInfo?.negsStatusEffects);
        var actions = SerializePokemonActions(ce, stateInfo, matchId, isSelf, (isSelf && isActive) ? cardInfo : null);

        return new PokemonSummary
        {
            entityId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID),
            cardSourceId = ce.cardSourceID,
            cardName = ce.cardName,
            stage = ce.cardSource?.cardStage.ToString(),
            types = ce.baseCardType?.Select(t => CardInfoService.ToShortTypeCode(t.ToString())).ToList() ?? new List<string>(),
            hp = hp,
            baseHp = hp != baseHp ? (int?)baseHp : null,
            damage = dmg > 0 ? (int?)dmg : null,
            weakness = weakness,
            resistance = resistance,
            retreatCost = retreatCost,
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

            var (dmg, hasEffect) = EntityHelper.LookupActionMeta(ce, actionName);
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
}
