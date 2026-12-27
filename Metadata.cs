using System.Runtime.CompilerServices;
using Quaxly.PatchRuntime.Log;

[assembly: InternalsVisibleTo("Quaxly.McpBridge.Tests")]

namespace Quaxly.McpBridge;

public static partial class Metadata
{
    public static PatchLogger Log { get; } = PatchLog.For(PluginId);
}
