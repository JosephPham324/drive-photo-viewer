namespace DriveGalleryApi.Models;

public class GoogleDriveOptions
{
    public const string SectionName = "GoogleDrive";

    public string ApiKey { get; set; } = string.Empty;
    public string FolderId { get; set; } = string.Empty;
    public string AdminSecret { get; set; } = string.Empty;

    /// <summary>
    /// When true (or when ApiKey is unset in Development), provides rich sample photo data for local testing.
    /// </summary>
    public bool UseMock { get; set; } = false;
}
