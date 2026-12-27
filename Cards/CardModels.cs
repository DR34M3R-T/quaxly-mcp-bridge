namespace Quaxly.McpBridge.Cards;

internal sealed class CardInfoPayload
{
    public bool ok { get; set; }
    public int count { get; set; }
    public List<CardInfoItem> cards { get; set; } = new();
}

internal sealed class CardInfoItem
{
    public string cardId { get; set; } = string.Empty;
    public string? name { get; set; }
    public string? englishName { get; set; }
    public string category { get; set; } = string.Empty;
    public string stage { get; set; } = string.Empty;
    public List<string> types { get; set; } = new();
    public int hp { get; set; }
    public string? weakness { get; set; }
    public string? resistance { get; set; }
    public int retreatCost { get; set; }
    public int prizeValue { get; set; }
    public bool isTera { get; set; }
    public string? evolvesFrom { get; set; }
    public string? evolvesInto { get; set; }
    public string? regulationMark { get; set; }
    public List<CardActionItem> actions { get; set; } = new();
}

internal sealed class CardActionItem
{
    public string? name { get; set; }
    public string? englishName { get; set; }
    public string? cost { get; set; }
    public string? dmg { get; set; }
    public string text { get; set; } = string.Empty;
}

internal sealed class CollectionSearchPayload
{
    public bool ok { get; set; }
    public int totalMatches { get; set; }
    public int count { get; set; }
    public List<CollectionCardItem> cards { get; set; } = new();
}

internal sealed class CollectionCardItem
{
    public string cardId { get; set; } = string.Empty;
    public string? name { get; set; }
    public string? setId { get; set; }
    public string? displayNumber { get; set; }
    public string? regulation { get; set; }
    public List<string>? formats { get; set; }
    public string tag { get; set; } = string.Empty;
    public int owned { get; set; }
}
