using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.SmartLibraries.Tasks;

/// <summary>
/// Picks new default cover images for smart libraries that have no uploaded image.
/// </summary>
public class RotateLibraryImagesTask : IScheduledTask
{
    private readonly PlaceholderLibraryService _placeholderLibraryService;
    private readonly LibraryImageService _libraryImageService;

    /// <summary>
    /// Initializes a new instance of the <see cref="RotateLibraryImagesTask"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    /// <param name="libraryImageService">Instance of the <see cref="LibraryImageService"/> class.</param>
    public RotateLibraryImagesTask(PlaceholderLibraryService placeholderLibraryService, LibraryImageService libraryImageService)
    {
        _placeholderLibraryService = placeholderLibraryService;
        _libraryImageService = libraryImageService;
    }

    /// <inheritdoc />
    public string Name => "Rotate smart library images";

    /// <inheritdoc />
    public string Key => "SmartLibrariesRotateImages";

    /// <inheritdoc />
    public string Description => "Sets each smart library without an uploaded image to artwork from a random matching movie or show.";

    /// <inheritdoc />
    public string Category => "Smart Libraries";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var definitions = PlaceholderLibraryService.Definitions;
        for (var i = 0; i < definitions.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_libraryImageService.HasCustomImage(definitions[i].Id))
            {
                await _placeholderLibraryService.ApplyImageAsync(definitions[i], cancellationToken).ConfigureAwait(false);
            }

            progress.Report(100.0 * (i + 1) / definitions.Count);
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.Zero.Ticks };
    }
}
