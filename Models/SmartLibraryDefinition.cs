using System;

namespace Jellyfin.Plugin.SmartLibraries.Models;

/// <summary>
/// A smart library: a tag-filtered view over existing movies and series.
/// </summary>
public class SmartLibraryDefinition
{
    /// <summary>
    /// Gets or sets the smart library id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the library name shown to users.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the library is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the tags to match. An item matches if it has any of them.
    /// </summary>
    public string[] Tags { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the yearly visibility window applies.
    /// </summary>
    public bool ScheduleEnabled { get; set; }

    /// <summary>
    /// Gets or sets the month the visibility window starts (1-12).
    /// </summary>
    public int StartMonth { get; set; } = 1;

    /// <summary>
    /// Gets or sets the day of the month the visibility window starts.
    /// </summary>
    public int StartDay { get; set; } = 1;

    /// <summary>
    /// Gets or sets the month the visibility window ends (1-12), inclusive.
    /// </summary>
    public int EndMonth { get; set; } = 12;

    /// <summary>
    /// Gets or sets the day of the month the visibility window ends, inclusive.
    /// </summary>
    public int EndDay { get; set; } = 31;

    /// <summary>
    /// Gets or sets the users the library is shown to. Empty means all users.
    /// </summary>
    public Guid[] UserIds { get; set; } = [];
}
