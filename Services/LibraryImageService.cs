using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLibraries.Models;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibraries.Services;

/// <summary>
/// Manages smart library cover images: an uploaded image, or artwork from one of the library's items.
/// </summary>
public class LibraryImageService
{
    private static readonly ImageType[] _defaultImageTypes = [ImageType.Thumb, ImageType.Backdrop];

    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IUserManager _userManager;
    private readonly ILogger<LibraryImageService> _logger;
    private readonly string _imagesPath;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryImageService"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{LibraryImageService}"/> interface.</param>
    public LibraryImageService(
        ILibraryManager libraryManager,
        IProviderManager providerManager,
        IUserManager userManager,
        IApplicationPaths applicationPaths,
        ILogger<LibraryImageService> logger)
    {
        _libraryManager = libraryManager;
        _providerManager = providerManager;
        _userManager = userManager;
        _logger = logger;
        _imagesPath = Path.Combine(applicationPaths.DataPath, "smart-libraries", "images");
    }

    /// <summary>
    /// Returns whether a custom image has been uploaded for the smart library.
    /// </summary>
    /// <param name="definitionId">The smart library id.</param>
    /// <returns>True if a custom image exists.</returns>
    public bool HasCustomImage(Guid definitionId) => GetCustomImagePath(definitionId) is not null;

    /// <summary>
    /// Stores an uploaded image for the smart library, replacing any previous one.
    /// </summary>
    /// <param name="definitionId">The smart library id.</param>
    /// <param name="data">The image bytes.</param>
    /// <param name="mimeType">The image MIME type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task SaveCustomImageAsync(Guid definitionId, byte[] data, string mimeType, CancellationToken cancellationToken)
    {
        var extension = MimeTypes.ToExtension(mimeType) ?? throw new ArgumentException("Unsupported image type", nameof(mimeType));

        DeleteCustomImage(definitionId);
        Directory.CreateDirectory(_imagesPath);
        await File.WriteAllBytesAsync(Path.Combine(_imagesPath, definitionId.ToString("N") + extension), data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the uploaded image for the smart library, if any.
    /// </summary>
    /// <param name="definitionId">The smart library id.</param>
    public void DeleteCustomImage(Guid definitionId)
    {
        var path = GetCustomImagePath(definitionId);
        if (path is not null)
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Deletes uploaded images that belong to smart libraries that no longer exist.
    /// </summary>
    /// <param name="definitionIds">The ids of the existing smart libraries.</param>
    public void DeleteCustomImagesExcept(IReadOnlySet<Guid> definitionIds)
    {
        if (!Directory.Exists(_imagesPath))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_imagesPath))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id) || !definitionIds.Contains(id))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>
    /// Sets the placeholder library's Primary image: the uploaded image if there is one,
    /// otherwise the Thumb or Backdrop of a random matching item.
    /// </summary>
    /// <param name="definition">The smart library.</param>
    /// <param name="placeholderId">The placeholder library id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task ApplyImageAsync(SmartLibraryDefinition definition, Guid placeholderId, CancellationToken cancellationToken)
    {
        var placeholder = _libraryManager.GetItemById(placeholderId);
        if (placeholder is null)
        {
            return;
        }

        var source = GetCustomImagePath(definition.Id) ?? PickDefaultImage(definition);
        if (source is null)
        {
            // Don't leave a removed upload (or artwork from items no longer tagged) in place.
            _logger.LogDebug("Smart Libraries: no image available for {Name}", definition.Name);
            if (placeholder.HasImage(ImageType.Primary, 0))
            {
                await placeholder.DeleteImageAsync(ImageType.Primary, 0).ConfigureAwait(false);
            }

            return;
        }

        try
        {
            var stream = File.OpenRead(source);
            await using (stream.ConfigureAwait(false))
            {
                await _providerManager.SaveImage(placeholder, stream, MimeTypes.GetMimeType(source), ImageType.Primary, null, cancellationToken).ConfigureAwait(false);
            }

            await placeholder.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Smart Libraries: failed to set image for {Name} from {Source}", definition.Name, source);
        }
    }

    private string? GetCustomImagePath(Guid definitionId)
        => Directory.Exists(_imagesPath)
            ? Directory.EnumerateFiles(_imagesPath, definitionId.ToString("N") + ".*").FirstOrDefault()
            : null;

    private string? PickDefaultImage(SmartLibraryDefinition definition)
    {
        var tags = SmartLibraryVisibility.GetTags(definition);
        if (tags.Length == 0)
        {
            return null;
        }

        // Only use artwork every user who can see the library is allowed to see.
        var users = definition.UserIds.Length == 0
            ? _userManager.GetUsers().ToList()
            : definition.UserIds.Select(_userManager.GetUserById).OfType<Jellyfin.Database.Implementations.Entities.User>().ToList();

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Tags = tags,
            Recursive = true,
        });

        foreach (var item in items.OrderBy(_ => Random.Shared.Next()))
        {
            if (!users.All(item.IsVisibleStandalone))
            {
                continue;
            }

            var image = _defaultImageTypes
                .Where(type => item.HasImage(type, 0))
                .Select(type => item.GetImageInfo(type, 0))
                .FirstOrDefault(info => info.IsLocalFile && File.Exists(info.Path));
            if (image is not null)
            {
                return image.Path;
            }
        }

        return null;
    }
}
