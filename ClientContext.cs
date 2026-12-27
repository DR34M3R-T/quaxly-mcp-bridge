using Quaxly.McpBridge.Match.Lifecycle;

namespace Quaxly.McpBridge;

internal sealed class ApiError
{
    public bool ok { get; set; }
    public string? error { get; set; }

    public static ApiError Fail(string? error) => new() { ok = false, error = error };
}

internal sealed class HealthPayload
{
    public bool ok { get; set; }
    public string plugin { get; set; } = string.Empty;
    public string version { get; set; } = string.Empty;
    public string sceneName { get; set; } = string.Empty;
    public bool inLobby { get; set; }
    public bool inMatch { get; set; }
    public bool inMatchQueue { get; set; }
    public string? matchId { get; set; }
}

internal static class ClientContext
{
    public static MatchManager? SafeGetMatchManager()
    {
        try
        {
            return MatchManager.GetInstanceFromScene();
        }
        catch
        {
            return null;
        }
    }

    public static bool IsLobbyReady()
    {
        try
        {
            var mm = SafeGetMatchManager();
            if (mm?.currentMatch is not null) return false;
            return GameManager.instance?.initializedManagers == true &&
                   MainMenuSingleton.Instance is not null &&
                   MainMenuSingleton.CurrentOpenScreen is not null;
        }
        catch
        {
            return false;
        }
    }

    public static string GetActiveSceneName()
    {
        try
        {
            return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static bool SafeGetInMatchQueue()
    {
        try
        {
            return NetworkMatchController.inMatchQueue;
        }
        catch
        {
            return false;
        }
    }

    public static HealthPayload BuildHealthPayload()
    {
        var mm = SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        bool inMatch = mm is not null && match is not null && board is not null;
        return new HealthPayload
        {
            ok = true,
            plugin = Metadata.PluginId,
            version = Metadata.PluginVersion,
            sceneName = GetActiveSceneName(),
            inLobby = !inMatch && IsLobbyReady(),
            inMatch = inMatch,
            inMatchQueue = SafeGetInMatchQueue(),
            matchId = match?.matchID
        };
    }
}
