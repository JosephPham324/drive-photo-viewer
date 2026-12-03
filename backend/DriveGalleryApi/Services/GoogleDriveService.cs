using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DriveGalleryApi.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DriveGalleryApi.Services;

public class GoogleDriveService : IGoogleDriveService
{
    public const string HttpClientName = "GoogleDriveClient";
    public const string CacheKey = "DriveGallery_Images_List";
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    private const string GoogleDriveFilesEndpoint = "https://www.googleapis.com/drive/v3/files";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly GoogleDriveOptions _options;
    private readonly IHostEnvironment _env;
    private readonly ILogger<GoogleDriveService> _logger;

    public GoogleDriveService(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        IOptions<GoogleDriveOptions> options,
        IHostEnvironment env,
        ILogger<GoogleDriveService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _options = options.Value;
        _env = env;
        _logger = logger;
    }

    public async Task<IReadOnlyList<DriveFileDto>> GetGalleryImagesAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(CacheKey, out IReadOnlyList<DriveFileDto>? cachedImages) && cachedImages is not null)
        {
            _logger.LogDebug("Returning {Count} images from memory cache.", cachedImages.Count);
            return cachedImages;
        }

        // Check if mock mode is requested or if credentials are unset in Development
        if (_options.UseMock || (string.IsNullOrWhiteSpace(_options.ApiKey) && _env.IsDevelopment()))
        {
            _logger.LogInformation("Serving sample mock gallery images for local testing. (Set GoogleDrive:ApiKey & FolderId to use live Drive data).");
            var mockPhotos = MockGalleryProvider.GetSamplePhotos();
            _cache.Set(CacheKey, mockPhotos, CacheDuration);
            return mockPhotos;
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey) || string.IsNullOrWhiteSpace(_options.FolderId))
        {
            _logger.LogError("GoogleDrive configuration missing: ApiKey or FolderId is not configured.");
            throw new GoogleDriveApiException("Google Drive API configuration is incomplete.");
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);

        var query = $"'{_options.FolderId}' in parents and (mimeType contains 'image/' or mimeType contains 'video/') and trashed = false";
        var fields = "files(id,name,mimeType,description,createdTime,thumbnailLink,imageMediaMetadata(width,height),videoMediaMetadata(width,height,durationMillis))";
        var orderBy = "createdTime desc";
        var pageSize = "100";

        var queryParams = new Dictionary<string, string?>
        {
            ["q"] = query,
            ["fields"] = fields,
            ["orderBy"] = orderBy,
            ["pageSize"] = pageSize,
            ["key"] = _options.ApiKey
        };

        var requestUri = QueryHelpers.AddQueryString(GoogleDriveFilesEndpoint, queryParams);

        HttpResponseMessage response;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "HTTP transport failure while calling Google Drive API for folder {FolderId}.", _options.FolderId);
            throw new GoogleDriveApiException("Failed to communicate with Google Drive service.", ex);
        }

        if (!response.IsSuccessStatusCode)
        {
            // Sanitize query to prevent any possibility of leaking API key in logs
            var sanitizedParams = new Dictionary<string, string?>
            {
                ["q"] = query,
                ["fields"] = fields,
                ["orderBy"] = orderBy,
                ["pageSize"] = pageSize,
                ["key"] = "[REDACTED]"
            };
            var sanitizedUrl = QueryHelpers.AddQueryString(GoogleDriveFilesEndpoint, sanitizedParams);

            _logger.LogError("Google Drive API call failed with HTTP status {StatusCode}. Request URL: {SanitizedUrl}", 
                (int)response.StatusCode, sanitizedUrl);

            throw new GoogleDriveApiException(
                $"Google Drive upstream API returned status {(int)response.StatusCode}", 
                response.StatusCode);
        }

        GoogleDriveApiResponse? apiResult;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            apiResult = await JsonSerializer.DeserializeAsync<GoogleDriveApiResponse>(stream, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deserialize Google Drive API response.");
            throw new GoogleDriveApiException("Failed to process Google Drive API response payload.", ex);
        }

        var mappedFiles = new List<DriveFileDto>();
        if (apiResult?.Files is not null)
        {
            foreach (var file in apiResult.Files)
            {
                if (string.IsNullOrWhiteSpace(file.Id))
                {
                    continue;
                }

                var mimeType = file.MimeType ?? "image/jpeg";
                var isVideo = mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
                var isGif = mimeType.Equals("image/gif", StringComparison.OrdinalIgnoreCase);
                var mediaType = isVideo ? "video" : (isGif ? "gif" : "image");

                long? durationMillis = null;
                if (isVideo && long.TryParse(file.VideoMediaMetadata?.DurationMillis, out var parsedDuration))
                {
                    durationMillis = parsedDuration;
                }

                var width = isVideo ? file.VideoMediaMetadata?.Width : file.ImageMediaMetadata?.Width;
                var height = isVideo ? file.VideoMediaMetadata?.Height : file.ImageMediaMetadata?.Height;
                var thumbnailUrl = $"https://lh3.googleusercontent.com/d/{file.Id}=s600";
                var fullUrl = isVideo
                    ? $"https://drive.google.com/file/d/{file.Id}/preview"
                    : (isGif
                        ? $"https://lh3.googleusercontent.com/d/{file.Id}=s0"
                        : $"https://lh3.googleusercontent.com/d/{file.Id}=s1600");

                var tags = TagParser.ParseTags(file.Description);
                var dto = new DriveFileDto(
                    Id: file.Id,
                    Name: file.Name,
                    Description: file.Description,
                    Tags: tags,
                    CreatedTime: file.CreatedTime,
                    Width: width,
                    Height: height,
                    ThumbnailUrl: thumbnailUrl,
                    FullUrl: fullUrl,
                    MimeType: mimeType,
                    MediaType: mediaType,
                    DurationMillis: durationMillis
                );

                mappedFiles.Add(dto);
            }
        }

        _logger.LogInformation("Fetched and mapped {Count} images from Google Drive folder {FolderId}.", 
            mappedFiles.Count, _options.FolderId);

        _cache.Set(CacheKey, mappedFiles, CacheDuration);

        return mappedFiles;
    }

    public async Task StreamVideoAsync(string fileId, HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileId) || !Regex.IsMatch(fileId, @"^[a-zA-Z0-9_-]+$"))
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _logger.LogError("GoogleDrive configuration missing: ApiKey is not configured for video streaming.");
            throw new GoogleDriveApiException("Google Drive API configuration is incomplete.");
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        var requestUri = QueryHelpers.AddQueryString(
            $"{GoogleDriveFilesEndpoint}/{Uri.EscapeDataString(fileId)}",
            new Dictionary<string, string?>
            {
                ["alt"] = "media",
                ["key"] = _options.ApiKey
            });

        using var upstreamRequest = new HttpRequestMessage(HttpMethod.Get, requestUri);

        // Forward Range header so HTML5 <video> seeking works seamlessly
        if (httpContext.Request.Headers.TryGetValue("Range", out var rangeHeader) &&
            !string.IsNullOrWhiteSpace(rangeHeader))
        {
            upstreamRequest.Headers.TryAddWithoutValidation("Range", rangeHeader.ToString());
        }

        using var upstreamResponse = await client.SendAsync(
            upstreamRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!upstreamResponse.IsSuccessStatusCode && upstreamResponse.StatusCode != HttpStatusCode.PartialContent)
        {
            _logger.LogError("Google Drive video stream failed with HTTP status {StatusCode} for file {FileId}.",
                (int)upstreamResponse.StatusCode, fileId);
            throw new GoogleDriveApiException(
                $"Google Drive upstream API returned status {(int)upstreamResponse.StatusCode}",
                upstreamResponse.StatusCode);
        }

        httpContext.Response.StatusCode = (int)upstreamResponse.StatusCode;

        if (upstreamResponse.Content.Headers.ContentType is not null)
        {
            httpContext.Response.ContentType = upstreamResponse.Content.Headers.ContentType.ToString();
        }
        else
        {
            httpContext.Response.ContentType = "video/mp4";
        }

        if (upstreamResponse.Content.Headers.ContentLength.HasValue)
        {
            httpContext.Response.ContentLength = upstreamResponse.Content.Headers.ContentLength.Value;
        }

        if (upstreamResponse.Content.Headers.ContentRange is not null)
        {
            httpContext.Response.Headers.ContentRange = upstreamResponse.Content.Headers.ContentRange.ToString();
        }

        httpContext.Response.Headers.AcceptRanges = "bytes";

        await upstreamResponse.Content.CopyToAsync(httpContext.Response.Body, cancellationToken);
    }

    public void InvalidateCache()
    {
        _cache.Remove(CacheKey);
        _logger.LogInformation("Drive gallery cache key '{CacheKey}' was invalidated.", CacheKey);
    }
}
