namespace Quaxly.McpBridge.Diagnostics;

internal sealed class DebugFlagsPayload
{
    public bool isMyTurn { get; set; }
    public bool isSetupPhase { get; set; }
    public bool canPerformNewActions { get; set; }
    public bool isOperationProcessing { get; set; }
    public bool canEndTurn { get; set; }
    public bool endTurnPressed { get; set; }
    public bool showingSetupBanner { get; set; }
    public bool waitingForReady { get; set; }
    public bool gameOver { get; set; }
    public int turnNumber { get; set; }
    public int latestEventSeq { get; set; }
    public bool hasSelection { get; set; }
    public string? selectionId { get; set; }
    public string? selectionKind { get; set; }
    public bool isMulliganOpen { get; set; }
    public string? mulliganMode { get; set; }
}

internal sealed class DebugSnapshotPayload
{
    public bool ok { get; set; }
    public string timestamp { get; set; } = string.Empty;
    public string source { get; set; } = string.Empty;
    public string sceneName { get; set; } = string.Empty;
    public bool inLobby { get; set; }
    public bool inMatch { get; set; }
    public bool inMatchQueue { get; set; }
    public string? matchId { get; set; }
    public DebugFlagsPayload? flags { get; set; }
    public object? actions { get; set; }
    public object? state { get; set; }
    public object? recentEvents { get; set; }
}

internal sealed class DebugMarksPayload
{
    public bool ok { get; set; }
    public string logFile { get; set; } = string.Empty;
    public int count { get; set; }
    public List<DebugSnapshotPayload> marks { get; set; } = new();
}
