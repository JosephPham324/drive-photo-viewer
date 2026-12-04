using System.Text.Json;
using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public sealed class JsonAnalyticsService : IAnalyticsService
{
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

    public bool TryRecordEvent(string fileId, string eventType)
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

            IncrementCounters(fileStats, dailyBucket, normalizedType, now);
            PruneOldDailyBuckets();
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
        var safeDays = Math.Clamp(days, 1, 90);

        List<FileAnalyticsStats> fileSnapshots;
        Dictionary<string, DailyAnalyticsBucket> dailySnapshots;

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

        return new AnalyticsSummaryResponse(
            totalViews,
            totalShares,
            totalShareVisits,
            fileSnapshots.Count,
            dailyList,
            topFiles);
    }

    private static void IncrementCounters(
        FileAnalyticsStats fileStats,
        DailyAnalyticsBucket dailyBucket,
        string eventType,
        DateTimeOffset now)
    {
        fileStats.LastAccessedAt = now;
        switch (eventType)
        {
            case "view":
                fileStats.Views++;
                dailyBucket.Views++;
                break;
            case "share":
                fileStats.Shares++;
                dailyBucket.Shares++;
                break;
            case "share_visit":
                fileStats.ShareVisits++;
                dailyBucket.ShareVisits++;
                break;
        }
    }

    private void PruneOldDailyBuckets()
    {
        if (_store.Daily.Count <= 90) return;
        var cutoff = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-90).ToString("yyyy-MM-dd");
        var staleKeys = _store.Daily.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList();
        foreach (var key in staleKeys)
        {
            _store.Daily.Remove(key);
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
                Files = new Dictionary<string, FileAnalyticsStats>(loaded.Files, StringComparer.Ordinal),
                Daily = new Dictionary<string, DailyAnalyticsBucket>(loaded.Daily, StringComparer.Ordinal)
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
