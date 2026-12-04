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

    private JsonAnalyticsService CreateService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Analytics:DataPath"] = _dataPath
            })
            .Build();

        return new JsonAnalyticsService(config, new FakeHostEnvironment(_tempDir), NullLogger<JsonAnalyticsService>.Instance);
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

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "DriveGalleryApi.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
