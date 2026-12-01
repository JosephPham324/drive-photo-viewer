using System.Text.Json.Serialization;

namespace DriveGalleryApi.Models;

public record DriveFileDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("tags")] string[] Tags,
    [property: JsonPropertyName("createdTime")] DateTimeOffset CreatedTime,
    [property: JsonPropertyName("width")] int? Width,
    [property: JsonPropertyName("height")] int? Height,
    [property: JsonPropertyName("thumbnailUrl")] string ThumbnailUrl,
    [property: JsonPropertyName("fullUrl")] string FullUrl,
    [property: JsonPropertyName("mimeType")] string MimeType = "image/jpeg",
    [property: JsonPropertyName("mediaType")] string MediaType = "image",
    [property: JsonPropertyName("durationMillis")] long? DurationMillis = null
);
