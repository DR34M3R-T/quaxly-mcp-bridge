using Quaxly.McpBridge.Match.Lifecycle;

namespace Quaxly.McpBridge;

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

    public static object BuildHealthPayload()
    {
        var mm = SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        bool inMatch = mm is not null && match is not null && board is not null;
        return new
        {
            ok = true,
            plugin = Metadata.PluginId,
            version = Metadata.PluginVersion,
            sceneName = GetActiveSceneName(),
            inLobby = !inMatch && IsLobbyReady(),
            inMatch,
            inMatchQueue = SafeGetInMatchQueue(),
            matchId = match?.matchID
        };
    }
}
