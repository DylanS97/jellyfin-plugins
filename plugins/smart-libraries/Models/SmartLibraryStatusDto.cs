using System;

namespace Jellyfin.Plugin.SmartLibraries.Models;

/// <summary>
/// Current state of a smart library, for the config page.
/// </summary>
public class SmartLibraryStatusDto
{
    /// <summary>
    /// Gets or sets the smart library id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the placeholder library id, or null if it has not been created yet.
    /// </summary>
    public Guid? PlaceholderId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the library is enabled and inside its visibility window right now.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a custom image has been uploaded.
    /// </summary>
    public bool HasCustomImage { get; set; }
}
