using System.Text.Json;
using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public sealed class JsonAnalyticsService : IAnalyticsService
{
    private const int MaxRecentEvents = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly HashSet<string> ValidEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "view",
        "share",
        "share_visit"
    };

    private readonly string _dataPath;
    private readonly ILogger<JsonAnalyticsService> _logger;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _persistLock = new(1, 1);
    private readonly AnalyticsStoreData _store;

    private int _dirtyFlag;

    public JsonAnalyticsService(
        IConfiguration configuration,
        IHostEnvironment env,
        ILogger<JsonAnalyticsService> logger)
    {
        _logger = logger;
        var configuredPath = configuration["Analytics:DataPath"];
        _dataPath = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(env.ContentRootPath, "data", "analytics.json")
            : configuredPath;

        _store = LoadFromDisk();
    }

    public bool TryRecordEvent(string fileId, string eventType, string? clientIp = null)
    {
        if (string.IsNullOrWhiteSpace(fileId) || fileId.Length > 200)
        {
            return false;
        }

        var normalizedId = fileId.Trim();
        var normalizedType = eventType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!ValidEventTypes.Contains(normalizedType))
        {
            return false;
        }

        var normalizedIp = NormalizeIp(clientIp);
        var now = DateTimeOffset.UtcNow;
        var dayKey = now.ToString("yyyy-MM-dd");

        lock (_stateLock)
        {
            if (!_store.Files.TryGetValue(normalizedId, out var fileStats))
            {
                fileStats = new FileAnalyticsStats { FileId = normalizedId };
                _store.Files[normalizedId] = fileStats;
            }

            if (!_store.Daily.TryGetValue(dayKey, out var dailyBucket))
            {
                dailyBucket = new DailyAnalyticsBucket { Date = dayKey };
                _store.Daily[dayKey] = dailyBucket;
            }

            if (!_store.Ips.TryGetValue(normalizedIp, out var ipStats))
            {
                ipStats = new IpAnalyticsStats { Ip = normalizedIp, FirstSeenAt = now };
                _store.Ips[normalizedIp] = ipStats;
            }

            IncrementCounters(fileStats, dailyBucket, ipStats, normalizedType, now);

            _store.RecentEvents.Add(new AnalyticsRecentEvent
            {
                Timestamp = now,
                Ip = normalizedIp,
                EventType = normalizedType,
                FileId = normalizedId
            });

            if (_store.RecentEvents.Count > MaxRecentEvents)
            {
                _store.RecentEvents.RemoveRange(0, _store.RecentEvents.Count - MaxRecentEvents);
            }
        }

        SchedulePersist();
        return true;
    }

    public AnalyticsSummaryResponse GetSummary(
        IReadOnlyList<DriveFileDto> galleryItems,
        int topCount = 25,
        int days = 14)
    {
        var itemLookup = galleryItems.ToDictionary(i => i.Id, i => i, StringComparer.Ordinal);
        var safeTop = Math.Clamp(topCount, 1, 100);
        var safeDays = Math.Clamp(days, 1, 365);

        List<FileAnalyticsStats> fileSnapshots;
        Dictionary<string, DailyAnalyticsBucket> dailySnapshots;
        List<IpAnalyticsStats> ipSnapshots;
        List<AnalyticsRecentEvent> recentSnapshots;

        lock (_stateLock)
        {
            fileSnapshots = _store.Files.Values.Select(f => new FileAnalyticsStats
            {
                FileId = f.FileId,
                Views = f.Views,
                Shares = f.Shares,
                ShareVisits = f.ShareVisits,
                LastAccessedAt = f.LastAccessedAt
            }).ToList();

            dailySnapshots = _store.Daily.ToDictionary(
                kv => kv.Key,
                kv => new DailyAnalyticsBucket
                {
                    Date = kv.Value.Date,
                    Views = kv.Value.Views,
                    Shares = kv.Value.Shares,
                    ShareVisits = kv.Value.ShareVisits
                },
                StringComparer.Ordinal);

            ipSnapshots = _store.Ips.Values.Select(ip => new IpAnalyticsStats
            {
                Ip = ip.Ip,
                Views = ip.Views,
                Shares = ip.Shares,
                ShareVisits = ip.ShareVisits,
                FirstSeenAt = ip.FirstSeenAt,
                LastSeenAt = ip.LastSeenAt
            }).ToList();

            recentSnapshots = _store.RecentEvents
                .OrderByDescending(e => e.Timestamp)
                .Take(100)
                .ToList();
        }

        long totalViews = 0;
        long totalShares = 0;
        long totalShareVisits = 0;

        foreach (var stat in fileSnapshots)
        {
            totalViews += stat.Views;
            totalShares += stat.Shares;
            totalShareVisits += stat.ShareVisits;
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var dailyList = new List<DailyAnalyticsBucket>(safeDays);
        for (var i = safeDays - 1; i >= 0; i--)
        {
            var dateStr = today.AddDays(-i).ToString("yyyy-MM-dd");
            dailyList.Add(dailySnapshots.TryGetValue(dateStr, out var bucket)
                ? bucket
                : new DailyAnalyticsBucket { Date = dateStr });
        }

        var topFiles = fileSnapshots
            .OrderByDescending(f => f.Views + f.Shares + f.ShareVisits)
            .ThenByDescending(f => f.LastAccessedAt)
            .Take(safeTop)
            .Select(f =>
            {
                itemLookup.TryGetValue(f.FileId, out var meta);
                return new TopFileAnalyticsDto(
                    f.FileId,
                    meta?.Name ?? f.FileId,
                    meta?.MediaType ?? "image",
                    meta?.ThumbnailUrl ?? string.Empty,
                    f.Views,
                    f.Shares,
                    f.ShareVisits,
                    f.LastAccessedAt);
            })
            .ToList();

        var topIps = ipSnapshots
            .OrderByDescending(ip => ip.Views + ip.Shares + ip.ShareVisits)
            .ThenByDescending(ip => ip.LastSeenAt)
            .Take(safeTop)
            .Select(ip => new TopIpAnalyticsDto(
                ip.Ip,
                ip.Views,
                ip.Shares,
                ip.ShareVisits,
                ip.FirstSeenAt,
                ip.LastSeenAt))
            .ToList();

        var recentEvents = recentSnapshots
            .Select(e =>
            {
                itemLookup.TryGetValue(e.FileId, out var meta);
                return new RecentEventAnalyticsDto(
                    e.Timestamp,
                    e.Ip,
                    e.EventType,
                    e.FileId,
                    meta?.Name ?? e.FileId,
                    meta?.MediaType ?? "image");
            })
            .ToList();

        return new AnalyticsSummaryResponse(
            totalViews,
            totalShares,
            totalShareVisits,
            fileSnapshots.Count,
            ipSnapshots.Count,
            dailyList,
            topFiles,
            topIps,
            recentEvents);
    }

    private static string NormalizeIp(string? rawIp)
    {
        if (string.IsNullOrWhiteSpace(rawIp)) return "unknown";
        var cleaned = rawIp.Trim();
        if (cleaned.Length > 64) cleaned = cleaned[..64];
        return cleaned;
    }

    private static void IncrementCounters(
        FileAnalyticsStats fileStats,
        DailyAnalyticsBucket dailyBucket,
        IpAnalyticsStats ipStats,
        string eventType,
        DateTimeOffset now)
    {
        fileStats.LastAccessedAt = now;
        ipStats.LastSeenAt = now;

        switch (eventType)
        {
            case "view":
                fileStats.Views++;
                dailyBucket.Views++;
                ipStats.Views++;
                break;
            case "share":
                fileStats.Shares++;
                dailyBucket.Shares++;
                ipStats.Shares++;
                break;
            case "share_visit":
                fileStats.ShareVisits++;
                dailyBucket.ShareVisits++;
                ipStats.ShareVisits++;
                break;
        }
    }

    private AnalyticsStoreData LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_dataPath))
            {
                return new AnalyticsStoreData();
            }

            var json = File.ReadAllText(_dataPath);
            var loaded = JsonSerializer.Deserialize<AnalyticsStoreData>(json, JsonOptions);
            if (loaded is null) return new AnalyticsStoreData();

            return new AnalyticsStoreData
            {
                Files = new Dictionary<string, FileAnalyticsStats>(loaded.Files ?? new(), StringComparer.Ordinal),
                Daily = new Dictionary<string, DailyAnalyticsBucket>(loaded.Daily ?? new(), StringComparer.Ordinal),
                Ips = new Dictionary<string, IpAnalyticsStats>(loaded.Ips ?? new(), StringComparer.Ordinal),
                RecentEvents = loaded.RecentEvents ?? new List<AnalyticsRecentEvent>()
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load analytics store from {Path}; starting fresh.", _dataPath);
            return new AnalyticsStoreData();
        }
    }

    private void SchedulePersist()
    {
        if (Interlocked.Exchange(ref _dirtyFlag, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            // Small coalesce window so rapid bursts batch into one disk write
            await Task.Delay(250);
            await PersistSnapshotAsync();
        });
    }

    private async Task PersistSnapshotAsync()
    {
        await _persistLock.WaitAsync();
        try
        {
            Interlocked.Exchange(ref _dirtyFlag, 0);

            string json;
            lock (_stateLock)
            {
                json = JsonSerializer.Serialize(_store, JsonOptions);
            }

            var dir = Path.GetDirectoryName(_dataPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = $"{_dataPath}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(tempPath, json);
            File.Move(tempPath, _dataPath, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist analytics store to {Path}.", _dataPath);
        }
        finally
        {
            _persistLock.Release();
        }
    }
}
