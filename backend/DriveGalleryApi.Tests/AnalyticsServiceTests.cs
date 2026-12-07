using DriveGalleryApi.Models;
using DriveGalleryApi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DriveGalleryApi.Tests;

public class AnalyticsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dataPath;

    public AnalyticsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"drive-analytics-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dataPath = Path.Combine(_tempDir, "analytics.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    private static BotTrafficFilter CreateBotFilter(Dictionary<string, string?>? settings = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings ?? new Dictionary<string, string?>())
            .Build();

        return new BotTrafficFilter(config, NullLogger<BotTrafficFilter>.Instance);
    }

    private JsonAnalyticsService CreateService(Dictionary<string, string?>? extraSettings = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Analytics:DataPath"] = _dataPath
        };
        if (extraSettings is not null)
        {
            foreach (var kv in extraSettings)
            {
                settings[kv.Key] = kv.Value;
            }
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var botFilter = new BotTrafficFilter(config, NullLogger<BotTrafficFilter>.Instance);
        return new JsonAnalyticsService(config, new FakeHostEnvironment(_tempDir), botFilter, NullLogger<JsonAnalyticsService>.Instance);
    }

    [Fact]
    public void TryRecordEvent_TracksViewsSharesAndShareVisits()
    {
        var service = CreateService();

        Assert.True(service.TryRecordEvent("file-1", "view", "203.0.113.10"));
        Assert.True(service.TryRecordEvent("file-1", "view", "203.0.113.10"));
        Assert.True(service.TryRecordEvent("file-1", "share", "198.51.100.42"));
        Assert.True(service.TryRecordEvent("file-2", "share_visit", "198.51.100.42"));

        var items = new List<DriveFileDto>
        {
            new("file-1", "Sunset.jpg", "", Array.Empty<string>(), DateTimeOffset.UtcNow, 800, 600, "thumb-1", "full-1"),
            new("file-2", "Video.mp4", "", Array.Empty<string>(), DateTimeOffset.UtcNow, 1920, 1080, "thumb-2", "full-2", "video")
        };

        var summary = service.GetSummary(items, topCount: 10, days: 7);

        Assert.Equal(2, summary.TotalViews);
        Assert.Equal(1, summary.TotalShares);
        Assert.Equal(1, summary.TotalShareVisits);
        Assert.Equal(2, summary.TrackedFilesCount);
        Assert.Equal(2, summary.UniqueIpsCount);
        Assert.Equal(7, summary.Daily.Count);
        Assert.Equal("file-1", summary.TopFiles[0].FileId);
        Assert.Equal("Sunset.jpg", summary.TopFiles[0].Name);
        Assert.Equal(2, summary.TopFiles[0].Views);
        Assert.Equal(1, summary.TopFiles[0].Shares);
        Assert.Equal(2, summary.TopIps.Count);
        Assert.Equal(4, summary.RecentEvents.Count);
        Assert.Equal("198.51.100.42", summary.RecentEvents[0].Ip);
    }

    [Fact]
    public void TryRecordEvent_RejectsInvalidInputs()
    {
        var service = CreateService();

        Assert.False(service.TryRecordEvent("", "view"));
        Assert.False(service.TryRecordEvent("file-1", "delete"));
        Assert.False(service.TryRecordEvent(new string('a', 201), "view"));
    }

    [Fact]
    public async Task TryRecordEvent_PersistsAcrossServiceRestarts()
    {
        var writer = CreateService();
        Assert.True(writer.TryRecordEvent("file-persist", "view"));
        Assert.True(writer.TryRecordEvent("file-persist", "share"));

        // Wait briefly for coalesced background write
        await Task.Delay(500);
        Assert.True(File.Exists(_dataPath));

        var reader = CreateService();
        var summary = reader.GetSummary(Array.Empty<DriveFileDto>());
        Assert.Equal(1, summary.TotalViews);
        Assert.Equal(1, summary.TotalShares);
        Assert.Single(summary.TopFiles);
        Assert.Equal("file-persist", summary.TopFiles[0].FileId);
    }

    [Theory]
    [InlineData("2a03:2880:f806:25::", true)]
    [InlineData("2a03:2880:16ff:43::", true)]
    [InlineData("2a03:2880:ff:5::", true)]
    [InlineData("66.220.144.5", true)]
    [InlineData("::ffff:66.220.144.5", true)]
    [InlineData("66.249.66.1", true)]
    [InlineData("113.22.220.182", false)]
    [InlineData("203.0.113.10", false)]
    [InlineData("2001:db8::1", false)]
    public void BotTrafficFilter_IdentifiesCrawlerIps(string ip, bool expected)
    {
        var filter = CreateBotFilter();
        Assert.Equal(expected, filter.IsCrawlerIp(ip));
    }

    [Theory]
    [InlineData("facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)", true)]
    [InlineData("WhatsApp/2.23.20.0", true)]
    [InlineData("Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)", true)]
    [InlineData("TelegramBot (like TwitterBot)", true)]
    [InlineData("Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)", true)]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/125.0.0.0 Safari/537.36", false)]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 [FBAN/FBIOS;FBAV/440.0]", false)]
    public void BotTrafficFilter_IdentifiesCrawlerUserAgents(string userAgent, bool expected)
    {
        var filter = CreateBotFilter();
        Assert.Equal(expected, filter.IsCrawlerUserAgent(userAgent));
    }

    [Fact]
    public void BotTrafficFilter_SupportsEnvVarOverridesAndCustomPatterns()
    {
        // Extend defaults with comma-separated CIDRs, a single IP, an invalid entry, and custom UA
        var extended = CreateBotFilter(new Dictionary<string, string?>
        {
            ["Analytics:IgnoredCidrs"] = "198.51.100.0/24, 203.0.113.99, not-a-cidr",
            ["Analytics:IgnoredUserAgents"] = "MyCustomPreviewer, InternalMonitor"
        });

        Assert.True(extended.IsCrawlerIp("2a03:2880:f806:25::")); // default still active
        Assert.True(extended.IsCrawlerIp("198.51.100.42"));      // custom CIDR
        Assert.True(extended.IsCrawlerIp("203.0.113.99"));       // custom single IP
        Assert.False(extended.IsCrawlerIp("203.0.113.100"));     // adjacent IP not blocked
        Assert.True(extended.IsCrawlerUserAgent("MyCustomPreviewer/1.0"));
        Assert.True(extended.IsCrawlerUserAgent("facebookexternalhit/1.1"));

        // Replace defaults completely when UseDefaultBotFilters=false
        var customOnly = CreateBotFilter(new Dictionary<string, string?>
        {
            ["Analytics:UseDefaultBotFilters"] = "false",
            ["Analytics:IgnoredCidrs"] = "198.51.100.0/24",
            ["Analytics:IgnoredUserAgents"] = "OnlyThisBot"
        });

        Assert.False(customOnly.IsCrawlerIp("2a03:2880:f806:25::"));
        Assert.True(customOnly.IsCrawlerIp("198.51.100.7"));
        Assert.False(customOnly.IsCrawlerUserAgent("facebookexternalhit/1.1"));
        Assert.True(customOnly.IsCrawlerUserAgent("OnlyThisBot/2.0"));
    }

    [Fact]
    public async Task LoadFromDisk_CategorizesExistingCrawlerIpsAndHidesThemByDefault()
    {
        var writer = CreateService();
        Assert.True(writer.TryRecordEvent("file-1", "view", "113.22.220.182"));
        Assert.True(writer.TryRecordEvent("file-1", "share_visit", "2a03:2880:f806:25::"));
        Assert.True(writer.TryRecordEvent("file-1", "view", "2a03:2880:ff:5::"));

        await Task.Delay(500);
        Assert.True(File.Exists(_dataPath));

        var reader = CreateService();

        // Hidden by default
        var defaultSummary = reader.GetSummary(Array.Empty<DriveFileDto>(), includeBots: false);
        Assert.Equal(1, defaultSummary.UniqueIpsCount);
        Assert.Single(defaultSummary.TopIps);
        Assert.Equal("113.22.220.182", defaultSummary.TopIps[0].Ip);
        Assert.Single(defaultSummary.RecentEvents);
        Assert.Equal("113.22.220.182", defaultSummary.RecentEvents[0].Ip);
        Assert.Equal(2, defaultSummary.BotIpsCount);
        Assert.Equal(2, defaultSummary.BotEventsCount);
        Assert.False(defaultSummary.IncludesBots);

        // Visible with category when includeBots=true
        var detailedSummary = reader.GetSummary(Array.Empty<DriveFileDto>(), includeBots: true);
        Assert.Equal(3, detailedSummary.UniqueIpsCount);
        Assert.Equal(3, detailedSummary.RecentEvents.Count);
        Assert.True(detailedSummary.IncludesBots);
        var metaIp = Assert.Single(detailedSummary.TopIps, ip => ip.Ip == "2a03:2880:f806:25::");
        Assert.True(metaIp.IsBot);
        Assert.Equal("Meta / Facebook", metaIp.BotCategory);
    }

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "DriveGalleryApi.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
