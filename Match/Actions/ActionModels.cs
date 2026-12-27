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

internal sealed class ApiResult
{
    public bool ok { get; set; }
    public string? executed { get; set; }
    public string? error { get; set; }

    public static ApiResult Ok(string executed) => new() { ok = true, executed = executed };
    public static ApiResult Fail(string error) => new() { ok = false, error = error };
}

internal sealed class ActionsPayload
{
    public bool inMatch { get; set; }
    public string mode { get; set; } = "none";
    public bool? isMyTurn { get; set; }
    public bool? canPerformNewActions { get; set; }
    public bool? isOperationProcessing { get; set; }
    public object? selection { get; set; }
    public object? actions { get; set; }
}

internal sealed class MainActionItem
{
    public string type { get; set; } = string.Empty;
    public string? entityId { get; set; }
    public string? cardName { get; set; }
    public string? targetPos { get; set; }
    public List<string>? targetIds { get; set; }
    public string? actionGuid { get; set; }
    public string? actionName { get; set; }
    public string? previewDamage { get; set; }
}
