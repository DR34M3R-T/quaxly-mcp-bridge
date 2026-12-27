using Quaxly.McpBridge.Match.State;

namespace Quaxly.McpBridge.Match.Selection;

internal sealed class SelectionPayload
{
    public string? selectionId { get; set; }
    public string? originCardEntityId { get; set; }
    public string? originCard { get; set; }
    public string? originActionRefId { get; set; }
    public string? prompt { get; set; }
    public float selectionTime { get; set; }
    public SelectionDetails? details { get; set; }
}

internal sealed class SelectionDetails
{
    public string kind { get; set; } = string.Empty;
    public string? originCard { get; set; }
    public string? prompt { get; set; }
    public string? mode { get; set; }
    public string? selectionType { get; set; }
    public object? options { get; set; }

    // EntitySelection
    public bool? revealOnly { get; set; }
    public int? totalMinAmount { get; set; }
    public int? totalMaxAmount { get; set; }
    public List<SelectionCardItem>? revealedCards { get; set; }
    public List<EntitySelectionGroup>? available { get; set; }
    public UnavailableCardsSummary? unavailable { get; set; }

    // ReparentSelection
    public int? minReparented { get; set; }
    public int? maxReparented { get; set; }
    public int? maxTargets { get; set; }
    public int? maxRecvPerTarget { get; set; }
    public string? attachType { get; set; }
    public List<EntitySummary>? fromParents { get; set; }
    public List<EntitySummary>? toParents { get; set; }
    public List<ReparentOptionItem>? reparentOptions { get; set; }

    // DamageSelection
    public int? minSourceSelectionCount { get; set; }
    public int? maxSourceSelectionCount { get; set; }
    public int? minTargetSelectionCount { get; set; }
    public int? maxTargetSelectionCount { get; set; }
    public int? minMovableDamageTotal { get; set; }
    public int? maxMovableDamageTotal { get; set; }
    public int? minSendDamageSingle { get; set; }
    public int? maxSendDamageSingle { get; set; }
    public int? minRecvDamageSingle { get; set; }
    public int? maxRecvDamageSingle { get; set; }
    public int? minDamageIncrement { get; set; }
    public int? maxDamageIncrement { get; set; }
    public List<EntitySummary>? fromEntities { get; set; }
    public List<EntitySummary>? toEntities { get; set; }
    public List<DamageTargetItem>? targets { get; set; }
}

internal sealed class IndexedOption
{
    public int index { get; set; }
    public string text { get; set; } = string.Empty;
}

internal sealed class ActionSelectionOption
{
    public int index { get; set; }
    public string actionGuid { get; set; } = string.Empty;
    public string actionName { get; set; } = string.Empty;
    public string parentEntityId { get; set; } = string.Empty;
    public string? damage { get; set; }
    public string? previewDamage { get; set; }
    public bool isSelectable { get; set; }
}

internal sealed class SelectionCardItem
{
    public string? entityId { get; set; }
    public string? type { get; set; }
    public string? cardSourceId { get; set; }
    public string? cardName { get; set; }
    public string? pos { get; set; }
    public string? tag { get; set; }
    public int? hp { get; set; }
    public int? damage { get; set; }
    public int? count { get; set; }
    public List<string>? entityIds { get; set; }
}

internal sealed class EntitySelectionGroup
{
    public int groupIndex { get; set; }
    public object? groupTag { get; set; }
    public int minAmount { get; set; }
    public int maxAmount { get; set; }
    public int availableTotal { get; set; }
    public List<SelectionCardItem> cards { get; set; } = new();
}

internal sealed class UnavailableCardsSummary
{
    public int unavailableTotal { get; set; }
    public List<SelectionCardItem> cards { get; set; } = new();
}

internal sealed class ReparentOptionItem
{
    public int index { get; set; }
    public string entityId { get; set; } = string.Empty;
    public string cardName { get; set; } = string.Empty;
    public string prevPos { get; set; } = string.Empty;
}

internal sealed class DamageTargetItem
{
    public string entityId { get; set; } = string.Empty;
    public string? cardName { get; set; }
    public int currentDamageCounters { get; set; }
}
