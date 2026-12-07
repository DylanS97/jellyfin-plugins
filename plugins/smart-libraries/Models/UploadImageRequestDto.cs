namespace Jellyfin.Plugin.SmartLibraries.Models;

/// <summary>
/// A cover image upload from the config page.
/// </summary>
public class UploadImageRequestDto
{
    /// <summary>
    /// Gets or sets the image MIME type, e.g. image/jpeg.
    /// </summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the base64-encoded image data.
    /// </summary>
    public string Data { get; set; } = string.Empty;
}
