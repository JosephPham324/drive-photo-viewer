using System.Net;
using System.Text.Json;
using DriveGalleryApi.Models;
using DriveGalleryApi.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DriveGalleryApi.Tests;

public class GoogleDriveServiceTests
{
    private class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "DriveGalleryApi";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private class TestHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public TestHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    private class TestHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public TestHttpClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    [Fact]
    public async Task GetGalleryImagesAsync_SuccessfulResponse_MapsDtoAndCaches()
    {
        // Arrange
        var fakeApiResponse = new GoogleDriveApiResponse
        {
            Files = new List<GoogleDriveFileItem>
            {
                new()
                {
                    Id = "file-123",
                    Name = "Sunset.jpg",
                    Description = "Sunset at the beach #sunset #ocean",
                    CreatedTime = DateTimeOffset.Parse("2024-06-01T12:00:00Z"),
                    ImageMediaMetadata = new GoogleDriveImageMetadata { Width = 3840, Height = 2160 }
                }
            }
        };

        var json = JsonSerializer.Serialize(fakeApiResponse);
        int callCount = 0;

        var handler = new TestHttpMessageHandler(req =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler);
        var factory = new TestHttpClientFactory(httpClient);
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var options = Options.Create(new GoogleDriveOptions
        {
            ApiKey = "test-api-key",
            FolderId = "test-folder-id",
            AdminSecret = "secret"
        });
        var env = new TestHostEnvironment { EnvironmentName = Environments.Production };

        var service = new GoogleDriveService(factory, memoryCache, options, env, NullLogger<GoogleDriveService>.Instance);

        // Act - First call should hit HTTP
        var result1 = await service.GetGalleryImagesAsync();

        // Assert
        Assert.Single(result1);
        var item = result1[0];
        Assert.Equal("file-123", item.Id);
        Assert.Equal("Sunset.jpg", item.Name);
        Assert.Equal("https://lh3.googleusercontent.com/d/file-123=s600", item.ThumbnailUrl);
        Assert.Equal("https://lh3.googleusercontent.com/d/file-123=s1600", item.FullUrl);
        Assert.Equal(3840, item.Width);
        Assert.Equal(2160, item.Height);
        Assert.Equal(2, item.Tags.Length);
        Assert.Contains("sunset", item.Tags);
        Assert.Contains("ocean", item.Tags);
        Assert.Equal(1, callCount);

        // Act - Second call should hit memory cache (callCount remains 1)
        var result2 = await service.GetGalleryImagesAsync();
        Assert.Single(result2);
        Assert.Equal(1, callCount);

        // Act - Invalidate cache
        service.InvalidateCache();

        // Act - Third call should refetch from HTTP (callCount becomes 2)
        var result3 = await service.GetGalleryImagesAsync();
        Assert.Single(result3);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetGalleryImagesAsync_VideoAndGifItems_MapsMediaTypeAndUrlsCorrectly()
    {
        var fakeApiResponse = new GoogleDriveApiResponse
        {
            Files = new List<GoogleDriveFileItem>
            {
                new()
                {
                    Id = "gif-1",
                    Name = "wave.gif",
                    MimeType = "image/gif",
                    CreatedTime = DateTimeOffset.UtcNow,
                    ImageMediaMetadata = new GoogleDriveImageMetadata { Width = 480, Height = 270 }
                },
                new()
                {
                    Id = "vid-1",
                    Name = "clip.mp4",
                    MimeType = "video/mp4",
                    CreatedTime = DateTimeOffset.UtcNow,
                    VideoMediaMetadata = new GoogleDriveVideoMetadata { Width = 1920, Height = 1080, DurationMillis = "15500" }
                }
            }
        };

        var json = JsonSerializer.Serialize(fakeApiResponse);
        var handler = new TestHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var factory = new TestHttpClientFactory(new HttpClient(handler));
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var options = Options.Create(new GoogleDriveOptions
        {
            ApiKey = "test-api-key",
            FolderId = "test-folder-id",
            AdminSecret = "secret"
        });
        var env = new TestHostEnvironment { EnvironmentName = Environments.Production };

        var service = new GoogleDriveService(factory, memoryCache, options, env, NullLogger<GoogleDriveService>.Instance);

        var items = await service.GetGalleryImagesAsync();
        Assert.Equal(2, items.Count);

        var gif = items[0];
        Assert.Equal("gif", gif.MediaType);
        Assert.Equal("https://lh3.googleusercontent.com/d/gif-1=s0", gif.FullUrl);

        var vid = items[1];
        Assert.Equal("video", vid.MediaType);
        Assert.Equal(1920, vid.Width);
        Assert.Equal(1080, vid.Height);
        Assert.Equal(15500, vid.DurationMillis);
        Assert.Equal("https://drive.google.com/file/d/vid-1/preview", vid.FullUrl);
        Assert.Equal("https://lh3.googleusercontent.com/d/vid-1=s600", vid.ThumbnailUrl);
    }

    [Fact]
    public async Task GetGalleryImagesAsync_MockModeInDevelopment_ReturnsSamplePhotosWithoutHttp()
    {
        var factory = new TestHttpClientFactory(new HttpClient());
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var options = Options.Create(new GoogleDriveOptions
        {
            ApiKey = "", // empty key in development
            FolderId = "",
            AdminSecret = "secret"
        });
        var env = new TestHostEnvironment { EnvironmentName = Environments.Development };

        var service = new GoogleDriveService(factory, memoryCache, options, env, NullLogger<GoogleDriveService>.Instance);

        var photos = await service.GetGalleryImagesAsync();
        Assert.NotEmpty(photos);
        Assert.Contains(photos, p => p.Tags.Contains("mountains"));
    }

    [Fact]
    public async Task GetGalleryImagesAsync_UpstreamHttpError_ThrowsGoogleDriveApiExceptionWithoutLeakingSecrets()
    {
        // Arrange
        var handler = new TestHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("{\"error\":{\"code\":403,\"message\":\"The request is missing a valid API key.\"}}")
            });

        var httpClient = new HttpClient(handler);
        var factory = new TestHttpClientFactory(httpClient);
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var options = Options.Create(new GoogleDriveOptions
        {
            ApiKey = "secret-super-sensitive-key-12345",
            FolderId = "folder-id",
            AdminSecret = "secret"
        });
        var env = new TestHostEnvironment { EnvironmentName = Environments.Production };

        var service = new GoogleDriveService(factory, memoryCache, options, env, NullLogger<GoogleDriveService>.Instance);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<GoogleDriveApiException>(() => service.GetGalleryImagesAsync());
        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.DoesNotContain("secret-super-sensitive-key-12345", ex.Message);
    }
}
