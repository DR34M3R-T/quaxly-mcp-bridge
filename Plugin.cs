using HarmonyLib;
using Quaxly.McpBridge.Diagnostics;
using Quaxly.McpBridge.Match.Selection;
using Quaxly.McpBridge.Match.State;
using Quaxly.McpBridge.Server;
using Quaxly.PatchRuntime;
using Quaxly.PatchRuntime.Config;

namespace Quaxly.McpBridge;

public static class Plugin
{
    private static LocalHttpServer? _server;

    [PatchInit(Metadata.PluginId)]
    public static void Initialize()
    {
        try
        {
            var harmony = new Harmony(Metadata.PluginId);
            SelectionTracker.ApplyPatches(harmony);
            BattleLogTracker.ApplyPatches(harmony);

            var section = PatchConfig.For(Metadata.PluginId);
            int configPort = section.GetInt("port", 27182);
            var portStr = Environment.GetEnvironmentVariable("QUAXLY_MCP_PORT");
            int port = int.TryParse(portStr, out var envPort) && envPort > 0
                ? envPort
                : (configPort > 0 ? configPort : 27182);

            _server = new LocalHttpServer(port);
            _server.Start();
            DebugSnapshot.StartHotkeyWatcher();

            Metadata.Log.Info($"{Metadata.PluginId} {Metadata.PluginVersion} initialized on port {port}.");
        }
        catch (Exception ex)
        {
            Metadata.Log.Error($"Failed to initialize {Metadata.PluginId}: {ex}");
        }
    }
}
