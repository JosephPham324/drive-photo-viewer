using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DriveGalleryApi.Models;
using DriveGalleryApi.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DriveGalleryApi.Tests;

public class ApiEndpointsIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ApiEndpointsIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GoogleDrive:ApiKey", "super-secret-google-api-key");
            builder.UseSetting("GoogleDrive:FolderId", "folder-xyz-123");
            builder.UseSetting("GoogleDrive:AdminSecret", "valid-admin-secret-test-token");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://myuser.github.io");
            builder.UseSetting("Cors:AllowedOrigins:1", "http://localhost:5500");
            builder.UseSetting("Analytics:DataPath", Path.Combine(Path.GetTempPath(), $"analytics-int-{Guid.NewGuid():N}.json"));
        });
    }

    [Fact]
    public async Task HealthEndpoint_Returns200OkWithStatus()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Healthy", content);
    }

    [Fact]
    public async Task InvalidateEndpoint_MissingSecretHeader_Returns401Unauthorized()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsync("/api/drive-gallery/invalidate", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Missing X-Admin-Secret header", content);
    }

    [Fact]
    public async Task InvalidateEndpoint_WrongSecretHeader_Returns401Unauthorized()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/drive-gallery/invalidate");
        request.Headers.Add("X-Admin-Secret", "wrong-token-xyz");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task InvalidateEndpoint_ValidSecretHeader_Returns200Ok()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/drive-gallery/invalidate");
        request.Headers.Add("X-Admin-Secret", "valid-admin-secret-test-token");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Drive gallery cache invalidated successfully", content);
    }

    [Fact]
    public async Task DriveGalleryEndpoint_WhenDriveServiceSucceeds_Returns200WithCorsHeader()
    {
        var mockService = new MockSuccessDriveService();
        var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddScoped<IGoogleDriveService>(_ => mockService);
            });
        });

        var client = customFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery");
        request.Headers.Add("Origin", "https://myuser.github.io");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Verify CORS header
        Assert.True(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal("https://myuser.github.io", response.Headers.GetValues("Access-Control-Allow-Origin").First());

        var json = await response.Content.ReadAsStringAsync();
        var dtos = JsonSerializer.Deserialize<List<DriveFileDto>>(json);
        Assert.NotNull(dtos);
        Assert.Single(dtos);
        Assert.Equal("photo-1", dtos[0].Id);
        Assert.Equal("https://lh3.googleusercontent.com/d/photo-1=s600", dtos[0].ThumbnailUrl);
        Assert.Equal("https://lh3.googleusercontent.com/d/photo-1=s1600", dtos[0].FullUrl);
    }

    [Fact]
    public async Task DriveGalleryEndpoint_WhenUpstreamFails_Returns502WithoutLeakingSecrets()
    {
        var mockService = new MockFailingDriveService();
        var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddScoped<IGoogleDriveService>(_ => mockService);
            });
        });

        var client = customFactory.CreateClient();
        var response = await client.GetAsync("/api/drive-gallery");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Bad Gateway", body);
        Assert.DoesNotContain("super-secret-google-api-key", body);
    }

    private class MockSuccessDriveService : IGoogleDriveService
    {
        public Task<IReadOnlyList<DriveFileDto>> GetGalleryImagesAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<DriveFileDto> list = new List<DriveFileDto>
            {
                new(
                    Id: "photo-1",
                    Name: "mountains.jpg",
                    Description: "Mountain sunrise #nature",
                    Tags: new[] { "nature" },
                    CreatedTime: DateTimeOffset.UtcNow,
                    Width: 1920,
                    Height: 1080,
                    ThumbnailUrl: "https://lh3.googleusercontent.com/d/photo-1=s600",
                    FullUrl: "https://lh3.googleusercontent.com/d/photo-1=s1600"
                )
            };
            return Task.FromResult(list);
        }

        public Task StreamVideoAsync(string fileId, Microsoft.AspNetCore.Http.HttpContext httpContext, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void InvalidateCache() { }
    }

    private class MockFailingDriveService : IGoogleDriveService
    {
        public Task<IReadOnlyList<DriveFileDto>> GetGalleryImagesAsync(CancellationToken cancellationToken = default)
        {
            throw new GoogleDriveApiException("Google Drive returned 403 Forbidden");
        }

        public Task StreamVideoAsync(string fileId, Microsoft.AspNetCore.Http.HttpContext httpContext, CancellationToken cancellationToken = default)
            => throw new GoogleDriveApiException("Google Drive returned 403 Forbidden");

        public void InvalidateCache() { }
    }

    [Fact]
    public async Task AnalyticsSummary_MissingSecret_Returns401Unauthorized()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/analytics");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AnalyticsEvent_RejectsInvalidEventType()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/analytics/event", new { fileId = "photo-1", eventType = "share_visit" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AnalyticsFlow_TracksViewsSharesAndShareVisits()
    {
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Analytics:DataPath", Path.Combine(Path.GetTempPath(), $"analytics-flow-{Guid.NewGuid():N}.json"));
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IGoogleDriveService));
                if (descriptor != null) services.Remove(descriptor);
                services.AddScoped<IGoogleDriveService, MockSuccessDriveService>();
            });
        });

        var client = factory.CreateClient();

        using var viewReq = new HttpRequestMessage(HttpMethod.Post, "/api/drive-gallery/analytics/event")
        {
            Content = JsonContent.Create(new { fileId = "photo-1", eventType = "view" })
        };
        viewReq.Headers.Add("CF-Connecting-IP", "203.0.113.55");
        var viewResp = await client.SendAsync(viewReq);
        Assert.Equal(HttpStatusCode.Accepted, viewResp.StatusCode);

        var shareResp = await client.PostAsJsonAsync("/api/drive-gallery/analytics/event", new { fileId = "photo-1", eventType = "share" });
        Assert.Equal(HttpStatusCode.Accepted, shareResp.StatusCode);

        var sharePageResp = await client.GetAsync("/api/drive-gallery/share/photo-1");
        Assert.Equal(HttpStatusCode.OK, sharePageResp.StatusCode);

        using var summaryReq = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery/analytics");
        summaryReq.Headers.Add("X-Admin-Secret", "valid-admin-secret-test-token");
        var summaryResp = await client.SendAsync(summaryReq);
        Assert.Equal(HttpStatusCode.OK, summaryResp.StatusCode);

        var json = await summaryResp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("totalViews").GetInt64());
        Assert.Equal(1, doc.RootElement.GetProperty("totalShares").GetInt64());
        Assert.Equal(1, doc.RootElement.GetProperty("totalShareVisits").GetInt64());
        Assert.True(doc.RootElement.GetProperty("uniqueIpsCount").GetInt32() >= 1);

        var topIps = doc.RootElement.GetProperty("topIps");
        Assert.Contains(topIps.EnumerateArray(), ip => ip.GetProperty("ip").GetString() == "203.0.113.55");

        var topFiles = doc.RootElement.GetProperty("topFiles");
        Assert.Equal(1, topFiles.GetArrayLength());
        Assert.Equal("mountains.jpg", topFiles[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task AnalyticsFlow_IgnoresSocialMediaPreviewCrawlersWhileServingEmbeds()
    {
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Analytics:DataPath", Path.Combine(Path.GetTempPath(), $"analytics-bot-{Guid.NewGuid():N}.json"));
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IGoogleDriveService));
                if (descriptor != null) services.Remove(descriptor);
                services.AddScoped<IGoogleDriveService, MockSuccessDriveService>();
            });
        });

        var client = factory.CreateClient();

        // 1. Meta crawler IPv6 hitting share page (even with a generic browser UA)
        using var metaShareReq = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery/share/photo-1");
        metaShareReq.Headers.Add("CF-Connecting-IP", "2a03:2880:f806:25::");
        metaShareReq.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/125.0.0.0 Safari/537.36");
        var metaShareResp = await client.SendAsync(metaShareReq);
        Assert.Equal(HttpStatusCode.OK, metaShareResp.StatusCode);
        var shareHtml = await metaShareResp.Content.ReadAsStringAsync();
        Assert.Contains("og:image", shareHtml);

        // 2. Discordbot hitting share page from a non-Meta IP
        using var discordShareReq = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery/share/photo-1");
        discordShareReq.Headers.Add("CF-Connecting-IP", "198.51.100.77");
        discordShareReq.Headers.Add("User-Agent", "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)");
        var discordShareResp = await client.SendAsync(discordShareReq);
        Assert.Equal(HttpStatusCode.OK, discordShareResp.StatusCode);

        // 3. Meta crawler IPv6 triggering view event via JS execution
        using var metaViewReq = new HttpRequestMessage(HttpMethod.Post, "/api/drive-gallery/analytics/event")
        {
            Content = JsonContent.Create(new { fileId = "photo-1", eventType = "view" })
        };
        metaViewReq.Headers.Add("CF-Connecting-IP", "2a03:2880:ff:5::");
        var metaViewResp = await client.SendAsync(metaViewReq);
        Assert.Equal(HttpStatusCode.Accepted, metaViewResp.StatusCode);

        // 4. Real human visitor
        using var humanViewReq = new HttpRequestMessage(HttpMethod.Post, "/api/drive-gallery/analytics/event")
        {
            Content = JsonContent.Create(new { fileId = "photo-1", eventType = "view" })
        };
        humanViewReq.Headers.Add("CF-Connecting-IP", "113.22.220.182");
        humanViewReq.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/125.0.0.0 Safari/537.36");
        var humanViewResp = await client.SendAsync(humanViewReq);
        Assert.Equal(HttpStatusCode.Accepted, humanViewResp.StatusCode);

        // Verify default view hides crawlers while reporting bot counts
        using var summaryReq = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery/analytics");
        summaryReq.Headers.Add("X-Admin-Secret", "valid-admin-secret-test-token");
        var summaryResp = await client.SendAsync(summaryReq);
        Assert.Equal(HttpStatusCode.OK, summaryResp.StatusCode);

        var json = await summaryResp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("totalViews").GetInt64());
        Assert.Equal(0, doc.RootElement.GetProperty("totalShareVisits").GetInt64());
        Assert.Equal(1, doc.RootElement.GetProperty("uniqueIpsCount").GetInt32());
        Assert.Equal(3, doc.RootElement.GetProperty("botEventsCount").GetInt64());
        Assert.Equal(3, doc.RootElement.GetProperty("botIpsCount").GetInt32());
        Assert.False(doc.RootElement.GetProperty("includesBots").GetBoolean());

        var topIps = doc.RootElement.GetProperty("topIps");
        Assert.Equal(1, topIps.GetArrayLength());
        Assert.Equal("113.22.220.182", topIps[0].GetProperty("ip").GetString());

        // Verify detailed view (?includeBots=true) reveals categorized crawlers
        using var detailedReq = new HttpRequestMessage(HttpMethod.Get, "/api/drive-gallery/analytics?includeBots=true");
        detailedReq.Headers.Add("X-Admin-Secret", "valid-admin-secret-test-token");
        var detailedResp = await client.SendAsync(detailedReq);
        Assert.Equal(HttpStatusCode.OK, detailedResp.StatusCode);

        var detailedJson = await detailedResp.Content.ReadAsStringAsync();
        using var detailedDoc = JsonDocument.Parse(detailedJson);
        Assert.Equal(2, detailedDoc.RootElement.GetProperty("totalViews").GetInt64());
        Assert.Equal(2, detailedDoc.RootElement.GetProperty("totalShareVisits").GetInt64());
        Assert.Equal(4, detailedDoc.RootElement.GetProperty("uniqueIpsCount").GetInt32());
        Assert.True(detailedDoc.RootElement.GetProperty("includesBots").GetBoolean());

        var detailedIps = detailedDoc.RootElement.GetProperty("topIps").EnumerateArray().ToList();
        Assert.Contains(detailedIps, ip =>
            ip.GetProperty("ip").GetString() == "2a03:2880:f806:25::" &&
            ip.GetProperty("isBot").GetBoolean() &&
            ip.GetProperty("botCategory").GetString() == "Meta / Facebook");
        Assert.Contains(detailedIps, ip =>
            ip.GetProperty("ip").GetString() == "198.51.100.77" &&
            ip.GetProperty("isBot").GetBoolean() &&
            ip.GetProperty("botCategory").GetString() == "Discord");
    }
}
