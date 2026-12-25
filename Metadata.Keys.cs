using System.Reflection;

[assembly: AssemblyMetadata(Quaxly.McpBridge.Metadata.PluginIdMetadataKey, Quaxly.McpBridge.Metadata.PluginId)]
[assembly: AssemblyVersion(Quaxly.McpBridge.Metadata.PluginVersion)]
[assembly: AssemblyInformationalVersion(Quaxly.McpBridge.Metadata.PluginVersion)]

namespace Quaxly.McpBridge;

public static partial class Metadata
{
    public const string PluginIdMetadataKey = "QuaxlyPluginId";
    public const string PluginId = "Quaxly.McpBridge";
    public const string PluginVersion = "0.2.0";
}
