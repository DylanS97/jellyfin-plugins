using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLibraries.Models;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibraries.Services;

/// <summary>
/// Keeps one empty Jellyfin library per smart library, and maps placeholder library ids back to smart libraries.
/// </summary>
public sealed class PlaceholderLibraryService : IDisposable
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly IServerApplicationPaths _applicationPaths;
    private readonly IFileSystem _fileSystem;
    private readonly LibraryImageService _libraryImageService;
    private readonly ILogger<PlaceholderLibraryService> _logger;
    private readonly SemaphoreSlim _reconcileLock = new(1, 1);
    private readonly string _rootPath;
    private readonly string _librariesPath;

    private IReadOnlyDictionary<Guid, Guid> _definitionIdByPlaceholderId = new Dictionary<Guid, Guid>();

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaceholderLibraryService"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="libraryMonitor">Instance of the <see cref="ILibraryMonitor"/> interface.</param>
    /// <param name="applicationPaths">Instance of the <see cref="IServerApplicationPaths"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="libraryImageService">Instance of the <see cref="LibraryImageService"/> class.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{PlaceholderLibraryService}"/> interface.</param>
    public PlaceholderLibraryService(
        ILibraryManager libraryManager,
        ILibraryMonitor libraryMonitor,
        IServerApplicationPaths applicationPaths,
        IFileSystem fileSystem,
        LibraryImageService libraryImageService,
        ILogger<PlaceholderLibraryService> logger)
    {
        _libraryManager = libraryManager;
        _libraryMonitor = libraryMonitor;
        _applicationPaths = applicationPaths;
        _fileSystem = fileSystem;
        _libraryImageService = libraryImageService;
        _logger = logger;
        _rootPath = Path.GetFullPath(Path.Combine(applicationPaths.DataPath, "smart-libraries"));
        _librariesPath = Path.Combine(_rootPath, "libraries");

        if (Plugin.Instance is not null)
        {
            Plugin.Instance.ConfigurationChanged += OnConfigurationChanged;
        }
    }

    /// <summary>
    /// Gets the configured smart libraries.
    /// </summary>
    public static IReadOnlyList<SmartLibraryDefinition> Definitions
        => Plugin.Instance?.Configuration.SmartLibraries ?? [];

    /// <summary>
    /// Gets the smart library a placeholder library id belongs to.
    /// </summary>
    /// <param name="itemId">The item id, e.g. a parentId argument.</param>
    /// <returns>The smart library, or null if the id is not a placeholder library.</returns>
    public SmartLibraryDefinition? GetByPlaceholderId(Guid? itemId)
    {
        if (!itemId.HasValue || !_definitionIdByPlaceholderId.TryGetValue(itemId.Value, out var definitionId))
        {
            return null;
        }

        return Definitions.FirstOrDefault(d => d.Id.Equals(definitionId));
    }

    /// <summary>
    /// Gets the placeholder library id of a smart library.
    /// </summary>
    /// <param name="definitionId">The smart library id.</param>
    /// <returns>The placeholder library id, or null if it has not been created yet.</returns>
    public Guid? GetPlaceholderId(Guid definitionId)
    {
        foreach (var (placeholderId, id) in _definitionIdByPlaceholderId)
        {
            if (id.Equals(definitionId))
            {
                return placeholderId;
            }
        }

        return null;
    }

    /// <summary>
    /// Creates, renames and removes placeholder libraries so they match the configured smart libraries.
    /// Only libraries whose path is under the plugin's data folder are ever touched.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await _reconcileLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var definitions = Definitions.Where(d => !string.IsNullOrWhiteSpace(d.Name)).ToList();
            _logger.LogInformation(
                "Smart Libraries {Version}: syncing {Count} smart libraries in {Path}",
                typeof(PlaceholderLibraryService).Assembly.GetName().Version,
                definitions.Count,
                _rootPath);
            var needsImage = new List<SmartLibraryDefinition>();

            foreach (var definition in definitions)
            {
                var path = GetPlaceholderPath(definition.Id);
                Directory.CreateDirectory(path);

                var name = _fileSystem.GetValidFilename(definition.Name.Trim());
                var existing = FindByLocation(_libraryManager.GetVirtualFolders(), path);
                if (existing is null)
                {
                    _logger.LogInformation("Smart Libraries: creating library {Name}", name);
                    await _libraryManager.AddVirtualFolder(name, CollectionTypeOptions.mixed, CreateLibraryOptions(path), false).ConfigureAwait(false);
                    needsImage.Add(definition);
                }
                else if (!string.Equals(existing.Name, name, StringComparison.Ordinal)
                    && await TryRenameAsync(existing.Name, name).ConfigureAwait(false))
                {
                    needsImage.Add(definition);
                }
            }

            await RemoveOrphansAsync(definitions).ConfigureAwait(false);

            // RemoveVirtualFolder only deletes the library folder; without this the removed library stays in
            // users' library lists until the next library scan.
            await _libraryManager.ValidateTopLibraryFolders(cancellationToken).ConfigureAwait(false);

            var folders = _libraryManager.GetVirtualFolders();
            var map = new Dictionary<Guid, Guid>();
            foreach (var definition in definitions)
            {
                var folder = FindByLocation(folders, GetPlaceholderPath(definition.Id));
                if (folder is not null && Guid.TryParse(folder.ItemId, out var placeholderId))
                {
                    map[placeholderId] = definition.Id;
                }
                else
                {
                    _logger.LogError("Smart Libraries: library for {Name} could not be resolved", definition.Name);
                }
            }

            _definitionIdByPlaceholderId = map;

            foreach (var definition in needsImage)
            {
                await ApplyImageAsync(definition, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _reconcileLock.Release();
        }
    }

    /// <summary>
    /// Sets the cover image of a smart library's placeholder library.
    /// </summary>
    /// <param name="definition">The smart library.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task ApplyImageAsync(SmartLibraryDefinition definition, CancellationToken cancellationToken)
    {
        var placeholderId = GetPlaceholderId(definition.Id);
        if (placeholderId.HasValue)
        {
            await _libraryImageService.ApplyImageAsync(definition, placeholderId.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Plugin.Instance is not null)
        {
            Plugin.Instance.ConfigurationChanged -= OnConfigurationChanged;
        }

        _reconcileLock.Dispose();
    }

    private static LibraryOptions CreateLibraryOptions(string path)
        => new()
        {
            PathInfos = [new MediaPathInfo(path)],
            EnableRealtimeMonitor = false,
            EnablePhotos = false,
            EnableChapterImageExtraction = false,
            EnableTrickplayImageExtraction = false,
        };

    private static VirtualFolderInfo? FindByLocation(IEnumerable<VirtualFolderInfo> folders, string path)
        => folders.FirstOrDefault(f => f.Locations.Any(l => string.Equals(Path.GetFullPath(l), path, StringComparison.Ordinal)));

    private string GetPlaceholderPath(Guid definitionId)
        => Path.Combine(_librariesPath, definitionId.ToString("N"));

    private bool IsOwnedLocation(string location)
        => Path.GetFullPath(location).StartsWith(_rootPath + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private async Task RemoveOrphansAsync(IReadOnlyList<SmartLibraryDefinition> definitions)
    {
        var expectedPaths = definitions.Select(d => GetPlaceholderPath(d.Id)).ToHashSet(StringComparer.Ordinal);

        foreach (var folder in _libraryManager.GetVirtualFolders())
        {
            _logger.LogDebug("Smart Libraries: library {Name} has locations {Locations}", folder.Name, folder.Locations);
            if (folder.Locations.Length > 0
                && folder.Locations.All(IsOwnedLocation)
                && !folder.Locations.Any(l => expectedPaths.Contains(Path.GetFullPath(l))))
            {
                _logger.LogInformation("Smart Libraries: removing library {Name}", folder.Name);
                await _libraryManager.RemoveVirtualFolder(folder.Name, false).ConfigureAwait(false);
            }
        }

        var definitionIds = definitions.Select(d => d.Id).ToHashSet();
        if (Directory.Exists(_librariesPath))
        {
            foreach (var directory in Directory.EnumerateDirectories(_librariesPath))
            {
                if (!Guid.TryParse(Path.GetFileName(directory), out var id) || !definitionIds.Contains(id))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        _libraryImageService.DeleteCustomImagesExcept(definitionIds);

        // Placeholder folder from the phase 1 spike build.
        var spikePath = Path.Combine(_rootPath, "spike");
        if (Directory.Exists(spikePath))
        {
            Directory.Delete(spikePath, true);
        }
    }

    private async Task<bool> TryRenameAsync(string currentName, string newName)
    {
        // Mirrors LibraryStructureController.RenameVirtualFolder: a library is renamed by moving its folder.
        var rootPath = _applicationPaths.DefaultUserViewsPath;
        var currentPath = Path.Combine(rootPath, currentName);
        var newPath = Path.Combine(rootPath, newName);
        var caseOnly = string.Equals(currentPath, newPath, StringComparison.OrdinalIgnoreCase);

        if (!Directory.Exists(currentPath))
        {
            return false;
        }

        if (!caseOnly && Directory.Exists(newPath))
        {
            _logger.LogWarning("Smart Libraries: cannot rename library {Name} to {NewName}, a library with that name already exists", currentName, newName);
            return false;
        }

        _logger.LogInformation("Smart Libraries: renaming library {Name} to {NewName}", currentName, newName);
        _libraryMonitor.Stop();
        try
        {
            if (caseOnly)
            {
                var tempPath = Path.Combine(rootPath, Guid.NewGuid().ToString("N"));
                Directory.Move(currentPath, tempPath);
                currentPath = tempPath;
            }

            Directory.Move(currentPath, newPath);
        }
        finally
        {
            CollectionFolder.OnCollectionFolderChange();
            await _libraryManager.ValidateTopLibraryFolders(CancellationToken.None, true).ConfigureAwait(false);

            // Directory watchers may still pick up the move.
            await Task.Delay(1000).ConfigureAwait(false);
            _libraryMonitor.Start();
        }

        return true;
    }

    private async void OnConfigurationChanged(object? sender, BasePluginConfiguration configuration)
    {
        try
        {
            await ReconcileAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Smart Libraries: failed to sync libraries after a configuration change");
        }
    }
}
