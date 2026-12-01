using System.Text.Json.Serialization;

namespace DriveGalleryApi.Models;

public class GoogleDriveApiResponse
{
    [JsonPropertyName("files")]
    public List<GoogleDriveFileItem>? Files { get; set; }
}

public class GoogleDriveFileItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("createdTime")]
    public DateTimeOffset CreatedTime { get; set; }

    [JsonPropertyName("thumbnailLink")]
    public string? ThumbnailLink { get; set; }

    [JsonPropertyName("imageMediaMetadata")]
    public GoogleDriveImageMetadata? ImageMediaMetadata { get; set; }

    [JsonPropertyName("videoMediaMetadata")]
    public GoogleDriveVideoMetadata? VideoMediaMetadata { get; set; }
}

public class GoogleDriveImageMetadata
{
    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }
}

public class GoogleDriveVideoMetadata
{
    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }

    [JsonPropertyName("durationMillis")]
    public string? DurationMillis { get; set; }
}
