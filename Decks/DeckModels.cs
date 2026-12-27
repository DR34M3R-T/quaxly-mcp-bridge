namespace Quaxly.McpBridge.Decks;

internal sealed class PlayableModes
{
    public List<string> validRule { get; set; } = new();
    public List<string> friendMatch { get; set; } = new();
    public bool testDeck { get; set; }
}

internal sealed class MissingCardInfo
{
    public string cardId { get; set; } = string.Empty;
    public string name { get; set; } = string.Empty;
    public int needed { get; set; }
    public int owned { get; set; }
}

internal sealed class DeckValidationResult
{
    public bool ValidStandard { get; set; }
    public bool ValidExpanded { get; set; }
    public bool ValidTrainerTrials { get; set; }
    public bool ValidIgnoreUnowned { get; set; }
    public PlayableModes PlayableModes { get; set; } = new();
    public List<MissingCardInfo> MissingCards { get; set; } = new();
    public List<string> ValidationErrors { get; set; } = new();
}

internal sealed class ActiveDecksInfo
{
    public string? Standard { get; set; }
    public string? Expanded { get; set; }
    public string? TrainerTrials { get; set; }
}

internal sealed class DeckListPayload
{
    public bool ok { get; set; }
    public ActiveDecksInfo activeDecks { get; set; } = new();
    public int totalCount { get; set; }
    public int page { get; set; }
    public int pageSize { get; set; }
    public int count { get; set; }
    public int remainingCount { get; set; }
    public bool hasMore { get; set; }
    public List<DeckItemPayload> decks { get; set; } = new();
}

internal sealed class DeckItemPayload
{
    public string? id { get; set; }
    public string? name { get; set; }
    public int size { get; set; }
    public bool validStandard { get; set; }
    public bool validExpanded { get; set; }
    public bool? starred { get; set; }
    public bool? isActiveStandard { get; set; }
    public bool? isActiveExpanded { get; set; }
    public PlayableModes? playableModes { get; set; }
    public List<MissingCardInfo>? missingCards { get; set; }
    public Dictionary<string, int>? cards { get; set; }
    public string? deckText { get; set; }
    public List<string>? previewCards { get; set; }
}

internal sealed class SelectDeckPayload
{
    public bool ok { get; set; }
    public string? deckId { get; set; }
    public string? deckName { get; set; }
    public string? gameMode { get; set; }
    public string? error { get; set; }
}

internal sealed class DeckIdName
{
    public string? id { get; set; }
    public string? name { get; set; }
}

internal sealed class DeckMutationPayload
{
    public bool ok { get; set; }
    public bool? created { get; set; }
    public bool? updated { get; set; }
    public bool? deleted { get; set; }
    public string? deckId { get; set; }
    public string? deckName { get; set; }
    public int? size { get; set; }
    public bool? setActiveSuccess { get; set; }
    public PlayableModes? playableModes { get; set; }
    public List<MissingCardInfo>? missingCards { get; set; }
    public List<string>? validationErrors { get; set; }
    public List<string>? invalidImportLines { get; set; }
    public string? deckText { get; set; }
    public string? error { get; set; }
    public List<DeckIdName>? matches { get; set; }
    public List<DeckIdName>? closeMatches { get; set; }
}
