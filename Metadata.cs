using Quaxly.PatchRuntime.Log;

namespace Quaxly.McpBridge;

public static partial class Metadata
{
    public static PatchLogger Log { get; } = PatchLog.For(PluginId);
}
