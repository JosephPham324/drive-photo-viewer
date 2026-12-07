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
    private readonly IBotTrafficFilter _botTrafficFilter;
    private readonly ILogger<JsonAnalyticsService> _logger;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _persistLock = new(1, 1);
    private readonly AnalyticsStoreData _store;

    private int _dirtyFlag;

    public JsonAnalyticsService(
        IConfiguration configuration,
        IHostEnvironment env,
        IBotTrafficFilter botTrafficFilter,
        ILogger<JsonAnalyticsService> logger)
    {
        _botTrafficFilter = botTrafficFilter;
        _logger = logger;
        var configuredPath = configuration["Analytics:DataPath"];
        _dataPath = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(env.ContentRootPath, "data", "analytics.json")
            : configuredPath;

        _store = LoadFromDisk(out var migrated);
        if (migrated)
        {
            SchedulePersist();
        }
    }

    public bool TryRecordEvent(string fileId, string eventType, string? clientIp = null, string? botCategory = null)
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
        var isBot = !string.IsNullOrWhiteSpace(botCategory);
        var normalizedCategory = isBot ? botCategory!.Trim() : null;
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
                ipStats = new IpAnalyticsStats
                {
                    Ip = normalizedIp,
                    IsBot = isBot,
                    BotCategory = normalizedCategory,
                    FirstSeenAt = now
                };
                _store.Ips[normalizedIp] = ipStats;
            }
            else if (isBot)
            {
                ipStats.IsBot = true;
                ipStats.BotCategory ??= normalizedCategory;
            }

            IncrementCounters(fileStats, dailyBucket, ipStats, normalizedType, isBot, now);

            var recentEvent = new AnalyticsRecentEvent
            {
                Timestamp = now,
                Ip = normalizedIp,
                EventType = normalizedType,
                FileId = normalizedId,
                IsBot = isBot,
                BotCategory = normalizedCategory
            };

            var targetList = isBot ? _store.RecentBotEvents : _store.RecentEvents;
            targetList.Add(recentEvent);
            if (targetList.Count > MaxRecentEvents)
            {
                targetList.RemoveRange(0, targetList.Count - MaxRecentEvents);
            }
        }

        SchedulePersist();
        return true;
    }

    public AnalyticsSummaryResponse GetSummary(
        IReadOnlyList<DriveFileDto> galleryItems,
        int topCount = 25,
        int days = 14,
        bool includeBots = false)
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
                BotViews = f.BotViews,
                BotShares = f.BotShares,
                BotShareVisits = f.BotShareVisits,
                LastAccessedAt = f.LastAccessedAt
            }).ToList();

            dailySnapshots = _store.Daily.ToDictionary(
                kv => kv.Key,
                kv => new DailyAnalyticsBucket
                {
                    Date = kv.Value.Date,
                    Views = kv.Value.Views,
                    Shares = kv.Value.Shares,
                    ShareVisits = kv.Value.ShareVisits,
                    BotViews = kv.Value.BotViews,
                    BotShares = kv.Value.BotShares,
                    BotShareVisits = kv.Value.BotShareVisits
                },
                StringComparer.Ordinal);

            ipSnapshots = _store.Ips.Values.Select(ip => new IpAnalyticsStats
            {
                Ip = ip.Ip,
                Views = ip.Views,
                Shares = ip.Shares,
                ShareVisits = ip.ShareVisits,
                IsBot = ip.IsBot,
                BotCategory = ip.BotCategory,
                FirstSeenAt = ip.FirstSeenAt,
                LastSeenAt = ip.LastSeenAt
            }).ToList();

            IEnumerable<AnalyticsRecentEvent> eventSource = includeBots
                ? _store.RecentEvents.Concat(_store.RecentBotEvents)
                : _store.RecentEvents;

            recentSnapshots = eventSource
                .OrderByDescending(e => e.Timestamp)
                .Take(100)
                .ToList();
        }

        long totalViews = 0;
        long totalShares = 0;
        long totalShareVisits = 0;
        long fileBotEvents = 0;

        var activeFiles = new List<(FileAnalyticsStats Stat, long Views, long Shares, long ShareVisits)>();
        foreach (var stat in fileSnapshots)
        {
            fileBotEvents += stat.BotViews + stat.BotShares + stat.BotShareVisits;

            var views = includeBots ? stat.Views + stat.BotViews : stat.Views;
            var shares = includeBots ? stat.Shares + stat.BotShares : stat.Shares;
            var shareVisits = includeBots ? stat.ShareVisits + stat.BotShareVisits : stat.ShareVisits;

            if (views + shares + shareVisits > 0)
            {
                totalViews += views;
                totalShares += shares;
                totalShareVisits += shareVisits;
                activeFiles.Add((stat, views, shares, shareVisits));
            }
        }

        var botIpsCount = ipSnapshots.Count(ip => ip.IsBot);
        var ipBotEvents = ipSnapshots.Where(ip => ip.IsBot).Sum(ip => ip.Views + ip.Shares + ip.ShareVisits);
        var botEventsCount = Math.Max(fileBotEvents, ipBotEvents);

        var visibleIps = includeBots
            ? ipSnapshots
            : ipSnapshots.Where(ip => !ip.IsBot).ToList();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var dailyList = new List<DailyAnalyticsBucket>(safeDays);
        for (var i = safeDays - 1; i >= 0; i--)
        {
            var dateStr = today.AddDays(-i).ToString("yyyy-MM-dd");
            if (dailySnapshots.TryGetValue(dateStr, out var bucket))
            {
                dailyList.Add(new DailyAnalyticsBucket
                {
                    Date = dateStr,
                    Views = includeBots ? bucket.Views + bucket.BotViews : bucket.Views,
                    Shares = includeBots ? bucket.Shares + bucket.BotShares : bucket.Shares,
                    ShareVisits = includeBots ? bucket.ShareVisits + bucket.BotShareVisits : bucket.ShareVisits,
                    BotViews = bucket.BotViews,
                    BotShares = bucket.BotShares,
                    BotShareVisits = bucket.BotShareVisits
                });
            }
            else
            {
                dailyList.Add(new DailyAnalyticsBucket { Date = dateStr });
            }
        }

        var topFiles = activeFiles
            .OrderByDescending(f => f.Views + f.Shares + f.ShareVisits)
            .ThenByDescending(f => f.Stat.LastAccessedAt)
            .Take(safeTop)
            .Select(f =>
            {
                itemLookup.TryGetValue(f.Stat.FileId, out var meta);
                return new TopFileAnalyticsDto(
                    f.Stat.FileId,
                    meta?.Name ?? f.Stat.FileId,
                    meta?.MediaType ?? "image",
                    meta?.ThumbnailUrl ?? string.Empty,
                    f.Views,
                    f.Shares,
                    f.ShareVisits,
                    f.Stat.LastAccessedAt);
            })
            .ToList();

        var topIps = visibleIps
            .OrderByDescending(ip => ip.Views + ip.Shares + ip.ShareVisits)
            .ThenByDescending(ip => ip.LastSeenAt)
            .Take(safeTop)
            .Select(ip => new TopIpAnalyticsDto(
                ip.Ip,
                ip.Views,
                ip.Shares,
                ip.ShareVisits,
                ip.FirstSeenAt,
                ip.LastSeenAt,
                ip.IsBot,
                ip.BotCategory))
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
                    meta?.MediaType ?? "image",
                    e.IsBot,
                    e.BotCategory);
            })
            .ToList();

        return new AnalyticsSummaryResponse(
            totalViews,
            totalShares,
            totalShareVisits,
            activeFiles.Count,
            visibleIps.Count,
            dailyList,
            topFiles,
            topIps,
            recentEvents,
            botEventsCount,
            botIpsCount,
            includeBots);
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
        bool isBot,
        DateTimeOffset now)
    {
        fileStats.LastAccessedAt = now;
        ipStats.LastSeenAt = now;

        switch (eventType)
        {
            case "view":
                if (isBot)
                {
                    fileStats.BotViews++;
                    dailyBucket.BotViews++;
                }
                else
                {
                    fileStats.Views++;
                    dailyBucket.Views++;
                }
                ipStats.Views++;
                break;
            case "share":
                if (isBot)
                {
                    fileStats.BotShares++;
                    dailyBucket.BotShares++;
                }
                else
                {
                    fileStats.Shares++;
                    dailyBucket.Shares++;
                }
                ipStats.Shares++;
                break;
            case "share_visit":
                if (isBot)
                {
                    fileStats.BotShareVisits++;
                    dailyBucket.BotShareVisits++;
                }
                else
                {
                    fileStats.ShareVisits++;
                    dailyBucket.ShareVisits++;
                }
                ipStats.ShareVisits++;
                break;
        }
    }

    private AnalyticsStoreData LoadFromDisk(out bool migrated)
    {
        migrated = false;
        try
        {
            if (!File.Exists(_dataPath))
            {
                return new AnalyticsStoreData();
            }

            var json = File.ReadAllText(_dataPath);
            var loaded = JsonSerializer.Deserialize<AnalyticsStoreData>(json, JsonOptions);
            if (loaded is null) return new AnalyticsStoreData();

            var ips = new Dictionary<string, IpAnalyticsStats>(loaded.Ips ?? new(), StringComparer.Ordinal);
            var reclassifiedIps = 0;
            foreach (var kv in ips)
            {
                if (!kv.Value.IsBot)
                {
                    var category = _botTrafficFilter.ClassifyCrawlerIp(kv.Key);
                    if (category is not null)
                    {
                        kv.Value.IsBot = true;
                        kv.Value.BotCategory = category;
                        reclassifiedIps++;
                    }
                }
            }

            var humanEvents = new List<AnalyticsRecentEvent>();
            var botEvents = new List<AnalyticsRecentEvent>(loaded.RecentBotEvents ?? new());
            var reclassifiedEvents = 0;

            foreach (var ev in loaded.RecentEvents ?? new List<AnalyticsRecentEvent>())
            {
                var category = ev.IsBot
                    ? (ev.BotCategory ?? "Bot / Crawler")
                    : _botTrafficFilter.ClassifyCrawlerIp(ev.Ip);

                if (category is not null)
                {
                    ev.IsBot = true;
                    ev.BotCategory = category;
                    botEvents.Add(ev);
                    reclassifiedEvents++;
                }
                else
                {
                    humanEvents.Add(ev);
                }
            }

            if (botEvents.Count > MaxRecentEvents)
            {
                botEvents = botEvents
                    .OrderBy(e => e.Timestamp)
                    .TakeLast(MaxRecentEvents)
                    .ToList();
            }

            if (reclassifiedIps > 0 || reclassifiedEvents > 0)
            {
                migrated = true;
                _logger.LogInformation(
                    "Categorized {ReclassifiedIps} existing crawler IPs and {ReclassifiedEvents} crawler events in analytics store.",
                    reclassifiedIps,
                    reclassifiedEvents);
            }

            return new AnalyticsStoreData
            {
                Files = new Dictionary<string, FileAnalyticsStats>(loaded.Files ?? new(), StringComparer.Ordinal),
                Daily = new Dictionary<string, DailyAnalyticsBucket>(loaded.Daily ?? new(), StringComparer.Ordinal),
                Ips = ips,
                RecentEvents = humanEvents,
                RecentBotEvents = botEvents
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
