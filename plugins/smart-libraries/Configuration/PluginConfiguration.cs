using Jellyfin.Plugin.SmartLibraries.Models;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SmartLibraries.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the smart libraries.
    /// </summary>
    public SmartLibraryDefinition[] SmartLibraries { get; set; } = [];
}
