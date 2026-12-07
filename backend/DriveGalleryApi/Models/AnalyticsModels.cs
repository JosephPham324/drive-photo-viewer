namespace DriveGalleryApi.Models;

public sealed record AnalyticsEventRequest(string FileId, string EventType);

public sealed class FileAnalyticsStats
{
    public string FileId { get; set; } = string.Empty;
    public long Views { get; set; }
    public long Shares { get; set; }
    public long ShareVisits { get; set; }
    public long BotViews { get; set; }
    public long BotShares { get; set; }
    public long BotShareVisits { get; set; }
    public DateTimeOffset? LastAccessedAt { get; set; }
}

public sealed class IpAnalyticsStats
{
    public string Ip { get; set; } = string.Empty;
    public long Views { get; set; }
    public long Shares { get; set; }
    public long ShareVisits { get; set; }
    public bool IsBot { get; set; }
    public string? BotCategory { get; set; }
    public DateTimeOffset? FirstSeenAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}

public sealed class AnalyticsRecentEvent
{
    public DateTimeOffset Timestamp { get; set; }
    public string Ip { get; set; } = "unknown";
    public string EventType { get; set; } = string.Empty;
    public string FileId { get; set; } = string.Empty;
    public bool IsBot { get; set; }
    public string? BotCategory { get; set; }
}

public sealed class DailyAnalyticsBucket
{
    public string Date { get; set; } = string.Empty;
    public long Views { get; set; }
    public long Shares { get; set; }
    public long ShareVisits { get; set; }
    public long BotViews { get; set; }
    public long BotShares { get; set; }
    public long BotShareVisits { get; set; }
}

public sealed class AnalyticsStoreData
{
    public Dictionary<string, FileAnalyticsStats> Files { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DailyAnalyticsBucket> Daily { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, IpAnalyticsStats> Ips { get; set; } = new(StringComparer.Ordinal);
    public List<AnalyticsRecentEvent> RecentEvents { get; set; } = new();
    public List<AnalyticsRecentEvent> RecentBotEvents { get; set; } = new();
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

public sealed record TopIpAnalyticsDto(
    string Ip,
    long Views,
    long Shares,
    long ShareVisits,
    DateTimeOffset? FirstSeenAt,
    DateTimeOffset? LastSeenAt,
    bool IsBot = false,
    string? BotCategory = null);

public sealed record RecentEventAnalyticsDto(
    DateTimeOffset Timestamp,
    string Ip,
    string EventType,
    string FileId,
    string FileName,
    string MediaType,
    bool IsBot = false,
    string? BotCategory = null);

public sealed record AnalyticsSummaryResponse(
    long TotalViews,
    long TotalShares,
    long TotalShareVisits,
    int TrackedFilesCount,
    int UniqueIpsCount,
    IReadOnlyList<DailyAnalyticsBucket> Daily,
    IReadOnlyList<TopFileAnalyticsDto> TopFiles,
    IReadOnlyList<TopIpAnalyticsDto> TopIps,
    IReadOnlyList<RecentEventAnalyticsDto> RecentEvents,
    long BotEventsCount = 0,
    int BotIpsCount = 0,
    bool IncludesBots = false);
