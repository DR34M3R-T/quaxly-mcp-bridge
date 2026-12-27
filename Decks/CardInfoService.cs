using System.Text.RegularExpressions;
using CardDatabase.DataAccess;
using MatchLogic;

namespace Quaxly.McpBridge.Decks;

internal static class CardInfoService
{
    private static readonly Dictionary<string, CardDataRow?> RowCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);

    public static CardDataRow? TryGetCardRow(string? cardSourceId)
    {
        if (string.IsNullOrWhiteSpace(cardSourceId)) return null;

        if (RowCache.TryGetValue(cardSourceId, out var cached))
        {
            return cached;
        }

        CardDatabaseManager? db;
        try
        {
            db = CardDatabaseManager.instance;
        }
        catch
        {
            return null;
        }

        if (db is null) return null;

        try
        {
            var row = db.TryGetCardFromDatabase(cardSourceId);
            RowCache[cardSourceId] = row;
            return row;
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

        var row = TryGetCardRow(cardId);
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
                    hasEffect = !string.IsNullOrWhiteSpace(StripRichText(desc));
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

    public static string ToShortTypeCode(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType)) return string.Empty;
        var t = rawType.Trim();
        if (t.Length == 1) return t.ToUpperInvariant();

        return t.ToUpperInvariant() switch
        {
            "GRASS" => "G",
            "FIRE" => "R",
            "WATER" => "W",
            "LIGHTNING" => "L",
            "PSYCHIC" => "P",
            "FIGHTING" => "F",
            "DARKNESS" => "D",
            "METAL" => "M",
            "FAIRY" => "Y",
            "DRAGON" => "N",
            "COLORLESS" => "C",
            _ => t
        };
    }

    public static string FormatEnergyToken(CardEntity energyCard)
    {
        bool isBasic = energyCard.cardSource?.cardFormat == CardFormat.BasicEnergy;
        if (!isBasic)
        {
            var row = TryGetCardRow(energyCard.cardSourceID);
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
                return ToShortTypeCode(firstType);
            }
            var ev = energyCard.cardSource?.energyVal;
            if (!string.IsNullOrWhiteSpace(ev))
            {
                return ToShortTypeCode(ev.Substring(0, 1));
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

        var row = TryGetCardRow(ce.cardSourceID);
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

    public static string GetCardNameBySourceId(string? cardSourceId)
    {
        var row = TryGetCardRow(cardSourceId);
        if (row is null) return string.Empty;
        if (!string.IsNullOrWhiteSpace(row.EnglishCardName)) return row.EnglishCardName;
        if (!string.IsNullOrWhiteSpace(row.LocalizedCardName)) return row.LocalizedCardName;
        return string.Empty;
    }

    public static string GetCardTagBySourceId(string? cardSourceId)
    {
        var row = TryGetCardRow(cardSourceId);
        if (row is null) return "Card";

        try
        {
            if (row.IsBasicEnergy()) return "BasicEnergy";
            if (row.IsSpecialEnergy()) return "SpecialEnergy";
            if (row.IsPokemonCard())
            {
                var st = row.CardStage.ToString();
                return string.IsNullOrWhiteSpace(st) || st == "NONE" ? "Pokemon" : st;
            }
            if (row.IsTrainerCard())
            {
                var cat = row.Category.ToString();
                if (cat.IndexOf("Supporter", StringComparison.OrdinalIgnoreCase) >= 0) return "Supporter";
                if (cat.IndexOf("Tool", StringComparison.OrdinalIgnoreCase) >= 0) return "Tool";
                if (cat.IndexOf("Stadium", StringComparison.OrdinalIgnoreCase) >= 0) return "Stadium";
                if (cat.IndexOf("Item", StringComparison.OrdinalIgnoreCase) >= 0) return "Item";
                return "Trainer";
            }
        }
        catch
        {
            // ignore DB lookup exceptions
        }

        return "Card";
    }

    public static object BuildCardInfoPayload(IReadOnlyList<string> ids, IReadOnlyList<string> names)
    {
        CardDatabaseManager? db;
        try
        {
            db = CardDatabaseManager.instance;
        }
        catch
        {
            db = null;
        }

        if (db is null)
        {
            return new { ok = false, error = "CardDatabaseManager is not available." };
        }

        var found = new Dictionary<string, CardDataRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            var row = TryGetCardRow(id.Trim());
            if (row is not null && !found.ContainsKey(row.CardID))
            {
                found[row.CardID] = row;
            }
        }

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var q = name.Trim();
            try
            {
                var matches = db.TryGetCardDataRowsFromDatabaseByKeyword(q);
                if (matches is null || matches.Count == 0) continue;

                var exact = matches
                    .Where(r => string.Equals(r.EnglishCardName, q, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.LocalizedCardName, q, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var candidates = (exact.Count > 0 ? exact : matches)
                    .OrderBy(r => string.Equals(r.RegulationsSymbol, "WIP", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(r => r.RegulationsSymbol ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var seenSigs = new HashSet<string>(StringComparer.Ordinal);
                int added = 0;
                foreach (var r in candidates)
                {
                    var sig = BuildFunctionalSignature(r);
                    if (!seenSigs.Add(sig)) continue;
                    if (!found.ContainsKey(r.CardID))
                    {
                        found[r.CardID] = r;
                    }
                    if (++added >= 5) break;
                }
            }
            catch
            {
                // ignore search errors per keyword
            }
        }

        var cards = found.Values.Select(SerializeCardDataRow).ToList();
        return new
        {
            ok = true,
            count = cards.Count,
            cards
        };
    }

    private static object SerializeCardDataRow(CardDataRow row)
    {
        var actions = new List<object>();
        try
        {
            var infos = row.GetActionInfos()?.ToList();
            if (infos is not null)
            {
                foreach (var a in infos)
                {
                    var name = !string.IsNullOrWhiteSpace(a.LocalizedName) ? a.LocalizedName : a.EnglishName;
                    var desc = !string.IsNullOrWhiteSpace(a.LocalizedDescription) ? a.LocalizedDescription : a.EnglishDescription;
                    actions.Add(new
                    {
                        name,
                        englishName = a.EnglishName,
                        cost = string.IsNullOrEmpty(a.Cost) ? null : a.Cost,
                        dmg = string.IsNullOrWhiteSpace(a.Damage) ? null : a.Damage.Trim(),
                        text = StripRichText(desc)
                    });
                }
            }
        }
        catch
        {
            // ignore
        }

        return new
        {
            cardId = row.CardID,
            name = row.LocalizedCardName,
            englishName = row.EnglishCardName,
            category = row.Category.ToString(),
            stage = row.CardStage.ToString(),
            types = ParseTyping(row.CardTyping),
            hp = row.HP,
            weakness = FormatModifier(row.WeaknessType, row.WeaknessAmount, "*"),
            resistance = FormatModifier(row.ResistanceType, row.ResistanceAmount, "-"),
            retreatCost = row.RetreatCost,
            prizeValue = SafePrizeValue(row),
            isTera = row.IsTera,
            evolvesFrom = string.IsNullOrWhiteSpace(row.EvolvesFrom) ? null : row.EvolvesFrom,
            evolvesInto = string.IsNullOrWhiteSpace(row.EvolvesInto) ? null : row.EvolvesInto,
            regulationMark = string.IsNullOrWhiteSpace(row.RegulationsSymbol) ? null : row.RegulationsSymbol,
            actions
        };
    }

    private static int SafePrizeValue(CardDataRow row)
    {
        try { return row.CalculatePrizeCardValue(); } catch { return 1; }
    }

    private static List<string> ParseTyping(string? cardTyping)
    {
        if (string.IsNullOrWhiteSpace(cardTyping)) return new List<string>();
        return cardTyping
            .Split(new[] { ',', '/', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(ToShortTypeCode)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();
    }

    private static string? FormatModifier(string? type, int amount, string op)
    {
        if (string.IsNullOrWhiteSpace(type) || amount <= 0) return null;
        return $"{ToShortTypeCode(type)}{op}{amount}";
    }

    private static string BuildFunctionalSignature(CardDataRow row)
    {
        var actSig = string.Empty;
        try
        {
            var infos = row.GetActionInfos()?.ToList();
            if (infos is not null)
            {
                actSig = string.Join("|", infos.Select(a =>
                    $"{a.EnglishName}:{a.Cost}:{a.Damage}:{StripRichText(a.EnglishDescription)}"));
            }
        }
        catch
        {
            // ignore
        }
        return $"{row.EnglishCardName}|{row.CardStage}|{row.HP}|{actSig}";
    }

    private static string StripRichText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return RichTextTagRegex.Replace(raw, string.Empty).Trim();
    }
}
