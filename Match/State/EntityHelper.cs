using MatchLogic;
using Quaxly.McpBridge.Cards;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.State;

internal static class EntityHelper
{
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

    public static (string? damage, bool hasEffect) LookupActionMeta(CardEntity ce, string? actionName)
    {
        if (string.IsNullOrWhiteSpace(actionName)) return (null, false);

        if (TryLookupOnCard(ce.cardSourceID, actionName, out var dmg, out var hasEffect))
        {
            return (dmg, hasEffect);
        }

        if (ce.attachedTools is not null)
        {
            foreach (var tool in ce.attachedTools)
            {
                if (TryLookupOnCard(tool.cardSourceID, actionName, out dmg, out hasEffect))
                {
                    return (dmg, hasEffect);
                }
            }
        }

        return (null, false);
    }

    private static bool TryLookupOnCard(string? cardId, string actionName, out string? dmg, out bool hasEffect)
    {
        dmg = null;
        hasEffect = false;

        var row = CardInfoService.TryGetCardRow(cardId);
        if (row is null) return false;

        try
        {
            var infos = row.GetActionInfos()?.ToList();
            if (infos is null) return false;

            foreach (var a in infos)
            {
                if (string.Equals(a.EnglishName, actionName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.LocalizedName, actionName, StringComparison.OrdinalIgnoreCase))
                {
                    dmg = string.IsNullOrWhiteSpace(a.Damage) ? null : a.Damage.Trim();
                    var desc = !string.IsNullOrWhiteSpace(a.LocalizedDescription) ? a.LocalizedDescription : a.EnglishDescription;
                    hasEffect = !string.IsNullOrWhiteSpace(CardInfoService.StripRichText(desc));
                    return true;
                }
            }
        }
        catch
        {
            // ignore DB lookup exceptions
        }

        return false;
    }

    public static string FormatEnergyToken(CardEntity energyCard)
    {
        bool isBasic = energyCard.cardSource?.cardFormat == CardFormat.BasicEnergy;
        if (!isBasic)
        {
            var row = CardInfoService.TryGetCardRow(energyCard.cardSourceID);
            try
            {
                isBasic = row?.IsBasicEnergy() == true;
            }
            catch
            {
                // ignore
            }
        }

        if (!isBasic)
        {
            var n = energyCard.cardName ?? string.Empty;
            if (n.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) && n.EndsWith(" Energy", StringComparison.OrdinalIgnoreCase))
            {
                isBasic = true;
            }
        }

        if (isBasic)
        {
            var firstType = energyCard.baseCardType?.FirstOrDefault().ToString();
            if (!string.IsNullOrWhiteSpace(firstType) && firstType != "NONE")
            {
                return CardInfoService.ToShortTypeCode(firstType);
            }
            var ev = energyCard.cardSource?.energyVal;
            if (!string.IsNullOrWhiteSpace(ev))
            {
                return CardInfoService.ToShortTypeCode(ev.Substring(0, 1));
            }
        }

        return energyCard.cardName ?? energyCard.cardSourceID ?? "Energy";
    }

    public static string GetCardTag(CardEntity ce)
    {
        var fmt = ce.cardSource?.cardFormat;
        if (fmt.HasValue && fmt.Value != CardFormat.NONE)
        {
            switch (fmt.Value)
            {
                case CardFormat.BasicEnergy:
                    return "BasicEnergy";
                case CardFormat.SpecialEnergy:
                    return "SpecialEnergy";
                case CardFormat.TrainerItem:
                case CardFormat.TrainerItemPokemon:
                    return "Item";
                case CardFormat.TrainerSupporter:
                    return "Supporter";
                case CardFormat.TrainerTool:
                    return "Tool";
                case CardFormat.TrainerStadium:
                    return "Stadium";
                case CardFormat.Pokemon:
                {
                    var st = ce.cardSource?.cardStage.ToString();
                    return string.IsNullOrWhiteSpace(st) || st == "NONE" ? "Pokemon" : st;
                }
            }
        }

        var row = CardInfoService.TryGetCardRow(ce.cardSourceID);
        if (row is not null)
        {
            try
            {
                if (row.IsBasicEnergy()) return "BasicEnergy";
                if (row.IsSpecialEnergy()) return "SpecialEnergy";
                if (row.IsPokemonCard())
                {
                    var st = ce.cardSource?.cardStage.ToString();
                    return string.IsNullOrWhiteSpace(st) || st == "NONE" ? "Pokemon" : st;
                }
                if (row.IsTrainerCard())
                {
                    if (ce.cardSource?.attachTargets?.Any(t => t.ToString().IndexOf("Tool", StringComparison.OrdinalIgnoreCase) >= 0) == true) return "Tool";
                    if (ce.cardSource?.attachTargets?.Any(t => t.ToString().IndexOf("Stadium", StringComparison.OrdinalIgnoreCase) >= 0) == true ||
                        ce.cardSource?.useActions?.Any(a => a.actionType == ActionType.Stadium) == true)
                    {
                        return "Stadium";
                    }
                    var cat = row.Category.ToString();
                    if (cat.IndexOf("Tool", StringComparison.OrdinalIgnoreCase) >= 0) return "Tool";
                    if (cat.IndexOf("Item", StringComparison.OrdinalIgnoreCase) >= 0) return "Item";
                    if (cat.IndexOf("Supporter", StringComparison.OrdinalIgnoreCase) >= 0) return "Supporter";
                    if (cat.IndexOf("Stadium", StringComparison.OrdinalIgnoreCase) >= 0) return "Stadium";
                    return cat;
                }
            }
            catch
            {
                // fallback below
            }
        }

        var stage = ce.cardSource?.cardStage;
        if (stage.HasValue && stage.Value != CardStage.NONE)
        {
            return stage.Value.ToString();
        }
        return "Card";
    }

    public static EntitySummary DescribeEntity(MatchBoard board, string entityId, string? matchId)
    {
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, entityId);
        var ent = board.GetEntityByID(entityId);
        if (ent is CardEntity ce)
        {
            var dmg = ce.damageCounters * 10;
            var cardInfo = TryGetCardInfo(ClientContext.SafeGetMatchManager(), ce.entityID);
            return new EntitySummary
            {
                entityId = shortId,
                cardName = ce.cardName,
                cardSourceId = ce.cardSourceID,
                pos = ce.currentGamePos.ToString(),
                damage = dmg > 0 ? (int?)dmg : null,
                hp = PokemonSerializer.GetEffectiveHp(ce, new StateInformation { isGameActive = true }, cardInfo),
                types = ce.baseCardType?.Select(t => CardInfoService.ToShortTypeCode(t.ToString())).ToList() ?? new List<string>()
            };
        }
        return new EntitySummary { entityId = shortId, type = ent?.GetType().Name ?? "Unknown" };
    }

    internal static string NormalizeEffectType(string rawType)
    {
        const string prefix = "MatchLogic.";
        return rawType.StartsWith(prefix, StringComparison.Ordinal)
            ? rawType.Substring(prefix.Length)
            : rawType;
    }

    internal static bool IsCosmeticEffectType(string shortType) =>
        shortType is "VFXEffect" or "PassiveVisualEffect" or "EvolveEffects";

    public static List<string> SerializeEntityEffects(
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
}
