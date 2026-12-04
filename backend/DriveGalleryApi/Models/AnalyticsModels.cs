namespace DriveGalleryApi.Models;

public sealed record AnalyticsEventRequest(string FileId, string EventType);

public sealed class FileAnalyticsStats
{
    public string FileId { get; set; } = string.Empty;
    public long Views { get; set; }
    public long Shares { get; set; }
    public long ShareVisits { get; set; }
    public DateTimeOffset? LastAccessedAt { get; set; }
}

public sealed class DailyAnalyticsBucket
{
    public string Date { get; set; } = string.Empty;
    public long Views { get; set; }
    public long Shares { get; set; }
    public long ShareVisits { get; set; }
}

public sealed class AnalyticsStoreData
{
    public Dictionary<string, FileAnalyticsStats> Files { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DailyAnalyticsBucket> Daily { get; set; } = new(StringComparer.Ordinal);
}

public sealed record TopFileAnalyticsDto(
    string FileId,
    string Name,
    string MediaType,
    string ThumbnailUrl,
    long Views,
    long Shares,
    long ShareVisits,
    DateTimeOffset? LastAccessedAt);

public sealed record AnalyticsSummaryResponse(
    long TotalViews,
    long TotalShares,
    long TotalShareVisits,
    int TrackedFilesCount,
    IReadOnlyList<DailyAnalyticsBucket> Daily,
    IReadOnlyList<TopFileAnalyticsDto> TopFiles);
