namespace Quaxly.McpBridge.Match.Actions;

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
