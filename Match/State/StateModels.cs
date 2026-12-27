namespace Quaxly.McpBridge.Match.State;

internal sealed class PollPayload
{
    public bool inMatch { get; set; }
    public bool inMatchQueue { get; set; }
    public string? matchId { get; set; }
    public bool? gameOver { get; set; }
    public bool? isMyTurn { get; set; }
    public bool? isSetupPhase { get; set; }
    public bool? setupReady { get; set; }
    public bool? canPerformNewActions { get; set; }
    public bool? isOperationProcessing { get; set; }
    public bool? canEndTurn { get; set; }
    public int? turnNumber { get; set; }
    public int? latestEventSeq { get; set; }
    public bool? hasSelection { get; set; }
    public string? selectionId { get; set; }
    public int debugMarkCount { get; set; }
}

internal sealed class BoardStatePayload
{
    public bool inMatch { get; set; }
    public string? matchId { get; set; }
    public bool? isMyTurn { get; set; }
    public bool? isSetupPhase { get; set; }
    public int? turnNumber { get; set; }
    public int? latestEventSeq { get; set; }
    public List<string>? newEvents { get; set; }
    public bool? gameOver { get; set; }
    public int? winner { get; set; }
    public CardBrief? stadium { get; set; }
    public PlayerBoardPayload? self { get; set; }
    public PlayerBoardPayload? opponent { get; set; }
    public object? pendingSelection { get; set; }
}

internal sealed class PlayerBoardPayload
{
    public int? benchLimit { get; set; }
    public int? supporterLimit { get; set; }
    public int? energyLimit { get; set; }
    public List<string>? playerEffects { get; set; }
    public PokemonSummary? active { get; set; }
    public List<PokemonSummary>? bench { get; set; }
    public List<string>? hand { get; set; }
    public int? handCount { get; set; }
    public int deckCount { get; set; }
    public int prizesRemaining { get; set; }
    public Dictionary<string, int>? discard { get; set; }
    public Dictionary<string, int>? lostZone { get; set; }
}

internal sealed class CardBrief
{
    public string entityId { get; set; } = string.Empty;
    public string? cardSourceId { get; set; }
    public string? cardName { get; set; }
}

internal sealed class EntitySummary
{
    public string entityId { get; set; } = string.Empty;
    public string? type { get; set; }
    public string? cardName { get; set; }
    public string? cardSourceId { get; set; }
    public string? pos { get; set; }
    public int? damage { get; set; }
    public int? hp { get; set; }
    public List<string>? types { get; set; }
}

internal sealed class PokemonSummary
{
    public string entityId { get; set; } = string.Empty;
    public string? cardSourceId { get; set; }
    public string? cardName { get; set; }
    public string? stage { get; set; }
    public List<string> types { get; set; } = new();
    public int hp { get; set; }
    public int? baseHp { get; set; }
    public int? damage { get; set; }
    public string? weakness { get; set; }
    public string? resistance { get; set; }
    public int retreatCost { get; set; }
    public int? baseRetreatCost { get; set; }
    public List<string>? energy { get; set; }
    public List<string>? tools { get; set; }
    public List<string>? effects { get; set; }
    public List<string>? actions { get; set; }
}
