using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.SmartLibraries.Tasks;

/// <summary>
/// Syncs the placeholder libraries with the configured smart libraries at server startup, once the library manager is ready.
/// </summary>
public class SyncPlaceholderLibrariesTask : IScheduledTask
{
    private readonly PlaceholderLibraryService _placeholderLibraryService;

    /// <summary>
    /// Initializes a new instance of the <see cref="SyncPlaceholderLibrariesTask"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    public SyncPlaceholderLibrariesTask(PlaceholderLibraryService placeholderLibraryService)
    {
        _placeholderLibraryService = placeholderLibraryService;
    }

    /// <inheritdoc />
    public string Name => "Sync smart libraries";

    /// <inheritdoc />
    public string Key => "SmartLibrariesSync";

    /// <inheritdoc />
    public string Description => "Creates, renames and removes the libraries used by Smart Libraries to match its settings.";

    /// <inheritdoc />
    public string Category => "Smart Libraries";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => _placeholderLibraryService.ReconcileAsync(cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
    }
}
