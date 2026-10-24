using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLibraries.Models;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLibraries.Api;

/// <summary>
/// Admin endpoints used by the Smart Libraries config page.
/// </summary>
[ApiController]
[Route("SmartLibraries")]
[Authorize(Policy = Policies.RequiresElevation)]
public class SmartLibrariesController : ControllerBase
{
    private const int MaxImageBytes = 10 * 1024 * 1024;

    private static readonly string[] _allowedMimeTypes = ["image/jpeg", "image/png", "image/webp"];

    private readonly PlaceholderLibraryService _placeholderLibraryService;
    private readonly LibraryImageService _libraryImageService;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="SmartLibrariesController"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    /// <param name="libraryImageService">Instance of the <see cref="LibraryImageService"/> class.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public SmartLibrariesController(
        PlaceholderLibraryService placeholderLibraryService,
        LibraryImageService libraryImageService,
        ILibraryManager libraryManager)
    {
        _placeholderLibraryService = placeholderLibraryService;
        _libraryImageService = libraryImageService;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets every tag used by movies and series across all libraries.
    /// </summary>
    /// <returns>The tag names, sorted.</returns>
    [HttpGet("Tags")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IEnumerable<string>> GetTags()
    {
        var tags = _libraryManager.GetTagNames(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
        });

        return Ok(tags.Order(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets the current state of every smart library.
    /// </summary>
    /// <returns>The smart library states.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IEnumerable<SmartLibraryStatusDto>> GetStatus()
    {
        var now = DateTime.Now;
        return Ok(PlaceholderLibraryService.Definitions.Select(d => new SmartLibraryStatusDto
        {
            Id = d.Id,
            PlaceholderId = _placeholderLibraryService.GetPlaceholderId(d.Id),
            IsActive = SmartLibraryVisibility.IsActive(d, now),
            HasCustomImage = _libraryImageService.HasCustomImage(d.Id),
        }));
    }

    /// <summary>
    /// Uploads a cover image for a smart library.
    /// </summary>
    /// <param name="id">The smart library id.</param>
    /// <param name="request">The image.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>No content.</returns>
    [HttpPost("{id}/Image")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UploadImage([FromRoute] Guid id, [FromBody] UploadImageRequestDto request, CancellationToken cancellationToken)
    {
        var definition = PlaceholderLibraryService.Definitions.FirstOrDefault(d => d.Id.Equals(id));
        if (definition is null)
        {
            return NotFound();
        }

        if (!_allowedMimeTypes.Contains(request.MimeType, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Only JPEG, PNG and WebP images are supported.");
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(request.Data);
        }
        catch (FormatException)
        {
            return BadRequest("Image data is not valid base64.");
        }

        if (data.Length == 0 || data.Length > MaxImageBytes)
        {
            return BadRequest("Images must be between 1 byte and 10 MB.");
        }

        await _libraryImageService.SaveCustomImageAsync(id, data, request.MimeType.ToLowerInvariant(), cancellationToken).ConfigureAwait(false);
        await _placeholderLibraryService.ApplyImageAsync(definition, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Removes a smart library's uploaded cover image, reverting to artwork from its items.
    /// </summary>
    /// <param name="id">The smart library id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>No content.</returns>
    [HttpDelete("{id}/Image")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteImage([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        var definition = PlaceholderLibraryService.Definitions.FirstOrDefault(d => d.Id.Equals(id));
        if (definition is null)
        {
            return NotFound();
        }

        _libraryImageService.DeleteCustomImage(id);
        await _placeholderLibraryService.ApplyImageAsync(definition, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }
}
