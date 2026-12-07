using System.Security.Cryptography;
using System.Text;
using DriveGalleryApi.Models;
using DriveGalleryApi.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Bind Google Drive configuration
builder.Services.Configure<GoogleDriveOptions>(
    builder.Configuration.GetSection(GoogleDriveOptions.SectionName));

// Register HttpClientFactory
builder.Services.AddHttpClient(GoogleDriveService.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});

// Register Memory Cache
builder.Services.AddMemoryCache();

// Register Google Drive & Analytics Services
builder.Services.AddScoped<IGoogleDriveService, GoogleDriveService>();
builder.Services.AddSingleton<IBotTrafficFilter, BotTrafficFilter>();
builder.Services.AddSingleton<IAnalyticsService, JsonAnalyticsService>();

// Configure Forwarded Headers for Nginx reverse proxy
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// Configure CORS
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "https://<username>.github.io", "http://localhost:5500", "http://127.0.0.1:5500" };

builder.Services.AddCors(options =>
{
    // Strict gallery policy: only GET and OPTIONS allowed from configured origins
    options.AddPolicy("GalleryCorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("GET", "OPTIONS")
              .WithHeaders("Content-Type", "Accept");
    });

    // Public analytics event ingestion policy
    options.AddPolicy("AnalyticsCorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("POST", "OPTIONS")
              .WithHeaders("Content-Type", "Accept");
    });

    // Admin policy for cache invalidation and analytics dashboard
    options.AddPolicy("AdminCorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("GET", "POST", "OPTIONS")
              .WithHeaders("Content-Type", "Accept", "X-Admin-Secret");
    });
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseCors();

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    timestamp = DateTimeOffset.UtcNow
}))
.WithName("HealthCheck");

// Gallery images endpoint (cached 5m by default; ?refresh=true bypasses cache; ?limit=N enables sliced pagination)
app.MapGet("/api/drive-gallery", async (
    IGoogleDriveService driveService,
    ILogger<Program> logger,
    CancellationToken ct,
    bool refresh = false,
    int offset = 0,
    int? limit = null,
    string? tags = null,
    string? q = null,
    string? mediaType = null) =>
{
    try
    {
        if (refresh)
        {
            driveService.InvalidateCache();
        }

        var allImages = await driveService.GetGalleryImagesAsync(ct);

        // Backwards-compatible full-array response when limit is not specified
        if (!limit.HasValue)
        {
            return Results.Ok(allImages);
        }

        var safeOffset = Math.Max(0, offset);
        var safeLimit = Math.Clamp(limit.Value, 1, 200);

        // Compute global tag counts from the full cached list
        var tagCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in allImages)
        {
            if (item.Tags is null) continue;
            foreach (var tag in item.Tags)
            {
                var normalized = tag.Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(normalized))
                {
                    tagCounts[normalized] = tagCounts.GetValueOrDefault(normalized) + 1;
                }
            }
        }

        IEnumerable<DriveFileDto> filtered = allImages;

        if (!string.IsNullOrWhiteSpace(mediaType) && !mediaType.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(p => string.Equals(p.MediaType ?? "image", mediaType, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(tags))
        {
            var requiredTags = tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                   .Select(t => t.ToLowerInvariant())
                                   .ToArray();
            if (requiredTags.Length > 0)
            {
                filtered = filtered.Where(p =>
                    p.Tags is not null &&
                    requiredTags.All(req => p.Tags.Any(t => t.Equals(req, StringComparison.OrdinalIgnoreCase))));
            }
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var query = q.Trim();
            filtered = filtered.Where(p =>
                (p.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (p.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (p.Tags?.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)) ?? false));
        }

        var filteredList = filtered as IList<DriveFileDto> ?? filtered.ToList();
        var pageItems = filteredList.Skip(safeOffset).Take(safeLimit).ToList();

        return Results.Ok(new
        {
            items = pageItems,
            totalCount = allImages.Count,
            filteredCount = filteredList.Count,
            offset = safeOffset,
            limit = safeLimit,
            hasMore = safeOffset + pageItems.Count < filteredList.Count,
            tagCounts
        });
    }
    catch (GoogleDriveApiException ex)
    {
        logger.LogError("Upstream Google Drive error: {Message}", ex.Message);
        return Results.Json(
            new { error = "Bad Gateway", message = "Failed to communicate with Google Drive service." },
            statusCode: StatusCodes.Status502BadGateway);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unexpected error retrieving gallery images.");
        return Results.Json(
            new { error = "Bad Gateway", message = "An upstream error occurred while loading gallery images." },
            statusCode: StatusCodes.Status502BadGateway);
    }
})
.RequireCors("GalleryCorsPolicy")
.WithName("GetDriveGallery");

// Open Graph / Twitter Card share page for chat & social link unfurling
app.MapGet("/api/drive-gallery/share/{id}", async (
    string id,
    HttpContext httpContext,
    IGoogleDriveService driveService,
    IAnalyticsService analyticsService,
    IBotTrafficFilter botTrafficFilter,
    CancellationToken ct) =>
{
    var allImages = await driveService.GetGalleryImagesAsync(ct);
    var item = allImages.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
    if (item is null)
    {
        return Results.NotFound();
    }

    var clientIp = GetClientIp(httpContext);
    var userAgent = httpContext.Request.Headers.UserAgent.ToString();
    var botCategory = botTrafficFilter.ClassifyAutomatedTraffic(userAgent, clientIp);
    analyticsService.TryRecordEvent(item.Id, "share_visit", clientIp, botCategory);

    var galleryOrigin = builder.Configuration["Gallery:PublicUrl"]
        ?? allowedOrigins.FirstOrDefault(o =>
            o.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !o.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
        ?? "https://gallery.omnischedule.space";
    var targetUrl = $"{galleryOrigin.TrimEnd('/')}/?id={Uri.EscapeDataString(item.Id)}";

    var request = httpContext.Request;
    var proxyOrigin = $"{request.Scheme}://{request.Host}";
    var shareUrl = $"{proxyOrigin}/api/drive-gallery/share/{Uri.EscapeDataString(item.Id)}";

    var isVideo = string.Equals(item.MediaType, "video", StringComparison.OrdinalIgnoreCase);
    var mediaImage = isVideo
        ? item.ThumbnailUrl
        : (!string.IsNullOrEmpty(item.FullUrl) ? item.FullUrl : item.ThumbnailUrl);
    if (!string.IsNullOrEmpty(mediaImage) && mediaImage.StartsWith('/'))
    {
        mediaImage = $"{proxyOrigin}{mediaImage}";
    }
    var videoUrl = $"{proxyOrigin}/api/drive-gallery/video/{Uri.EscapeDataString(item.Id)}";

    var encTitle = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(item.Name) ? "Drive Photo Viewer" : item.Name);
    var encDesc = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(item.Description) ? "Shared from Drive Photo Viewer" : item.Description);
    var encImage = System.Net.WebUtility.HtmlEncode(mediaImage);
    var encVideo = System.Net.WebUtility.HtmlEncode(videoUrl);
    var encShareUrl = System.Net.WebUtility.HtmlEncode(shareUrl);
    var encTargetUrl = System.Net.WebUtility.HtmlEncode(targetUrl);

    var videoDimensionTags = (isVideo && item.Width > 0 && item.Height > 0)
        ? $"""
            <meta property="og:video:width" content="{item.Width}" />
            <meta property="og:video:height" content="{item.Height}" />
          """
        : "";

    var videoTags = isVideo
        ? $"""
            <meta property="og:type" content="video.other" />
            <meta property="og:video" content="{encVideo}" />
            <meta property="og:video:secure_url" content="{encVideo}" />
            <meta property="og:video:type" content="video/mp4" />
            {videoDimensionTags}
            <meta name="twitter:card" content="summary_large_image" />
          """
        : """
            <meta property="og:type" content="website" />
            <meta name="twitter:card" content="summary_large_image" />
          """;

    var dimensionTags = (item.Width > 0 && item.Height > 0)
        ? $"""
            <meta property="og:image:width" content="{item.Width}" />
            <meta property="og:image:height" content="{item.Height}" />
          """
        : "";

    var html = $"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <title>{encTitle}</title>
          <meta property="og:title" content="{encTitle}" />
          <meta property="og:description" content="{encDesc}" />
          <meta property="og:url" content="{encShareUrl}" />
          <meta property="og:image" content="{encImage}" />
          {dimensionTags}
          <meta name="twitter:title" content="{encTitle}" />
          <meta name="twitter:description" content="{encDesc}" />
          <meta name="twitter:image" content="{encImage}" />
          {videoTags}
        </head>
        <body>
          <p>Redirecting to <a href="{encTargetUrl}">{encTitle}</a>...</p>
          <script>window.location.replace({System.Text.Json.JsonSerializer.Serialize(targetUrl)});</script>
        </body>
        </html>
        """;

    return Results.Content(html, "text/html; charset=utf-8");
})
.WithName("ShareDriveMedia");

// Video streaming proxy endpoint (supports Range requests for HTML5 <video>)
app.MapGet("/api/drive-gallery/video/{id}", async (
    string id,
    HttpContext httpContext,
    IGoogleDriveService driveService,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    try
    {
        await driveService.StreamVideoAsync(id, httpContext, ct);
    }
    catch (GoogleDriveApiException ex)
    {
        logger.LogError("Upstream Google Drive video error: {Message}", ex.Message);
        if (!httpContext.Response.HasStarted)
        {
            httpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
            await httpContext.Response.WriteAsJsonAsync(
                new { error = "Bad Gateway", message = "Failed to stream video from Google Drive." },
                ct);
        }
    }
    catch (OperationCanceledException)
    {
        // Client closed connection / seeked away — normal for video streaming
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unexpected error streaming video.");
        if (!httpContext.Response.HasStarted)
        {
            httpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
            await httpContext.Response.WriteAsJsonAsync(
                new { error = "Bad Gateway", message = "An upstream error occurred while streaming video." },
                ct);
        }
    }
})
.RequireCors("GalleryCorsPolicy")
.WithName("StreamDriveVideo");

static IResult? ValidateAdminSecret(HttpContext context, GoogleDriveOptions options, ILogger logger)
{
    var expectedSecret = options.AdminSecret;
    if (string.IsNullOrWhiteSpace(expectedSecret))
    {
        logger.LogWarning("Admin endpoint requested but GoogleDrive:AdminSecret is not configured.");
        return Results.Json(
            new { error = "Unauthorized", message = "Admin secret is not configured on the server." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    if (!context.Request.Headers.TryGetValue("X-Admin-Secret", out var providedSecret) ||
        string.IsNullOrEmpty(providedSecret))
    {
        logger.LogWarning("Admin endpoint rejected: Missing X-Admin-Secret header.");
        return Results.Json(
            new { error = "Unauthorized", message = "Missing X-Admin-Secret header." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    var expectedBytes = Encoding.UTF8.GetBytes(expectedSecret);
    var providedBytes = Encoding.UTF8.GetBytes(providedSecret.ToString());

    if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
    {
        logger.LogWarning("Admin endpoint rejected: Invalid X-Admin-Secret header.");
        return Results.Json(
            new { error = "Unauthorized", message = "Invalid secret." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    return null;
}

static string GetClientIp(HttpContext context)
{
    if (context.Request.Headers.TryGetValue("CF-Connecting-IP", out var cfIp) &&
        !string.IsNullOrWhiteSpace(cfIp))
    {
        return cfIp.ToString().Trim();
    }

    if (context.Request.Headers.TryGetValue("X-Forwarded-For", out var forwardedFor) &&
        !string.IsNullOrWhiteSpace(forwardedFor))
    {
        var first = forwardedFor.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first))
        {
            return first;
        }
    }

    if (context.Request.Headers.TryGetValue("X-Real-IP", out var realIp) &&
        !string.IsNullOrWhiteSpace(realIp))
    {
        return realIp.ToString().Trim();
    }

    return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

// Track file view or share event from gallery UI
var recordAnalyticsHandler = (
    HttpContext httpContext,
    AnalyticsEventRequest request,
    IAnalyticsService analyticsService,
    IBotTrafficFilter botTrafficFilter) =>
{
    if (request is null ||
        string.IsNullOrWhiteSpace(request.FileId) ||
        !(string.Equals(request.EventType, "view", StringComparison.OrdinalIgnoreCase) ||
          string.Equals(request.EventType, "share", StringComparison.OrdinalIgnoreCase)))
    {
        return Results.BadRequest(new { error = "Invalid analytics event payload." });
    }

    var clientIp = GetClientIp(httpContext);
    var userAgent = httpContext.Request.Headers.UserAgent.ToString();
    var botCategory = botTrafficFilter.ClassifyAutomatedTraffic(userAgent, clientIp);

    var recorded = analyticsService.TryRecordEvent(request.FileId, request.EventType, clientIp, botCategory);
    return recorded
        ? Results.Accepted()
        : Results.BadRequest(new { error = "Invalid analytics event payload." });
};

app.MapPost("/api/drive-gallery/analytics/event", recordAnalyticsHandler)
    .RequireCors("AnalyticsCorsPolicy")
    .WithName("RecordDriveGalleryAnalyticsEvent");

app.MapPost("/api/analytics/event", recordAnalyticsHandler)
    .RequireCors("AnalyticsCorsPolicy")
    .WithName("RecordAnalyticsEvent");

// Analytics summary endpoint (protected by X-Admin-Secret header)
var getAnalyticsSummaryHandler = async (
    HttpContext context,
    IGoogleDriveService driveService,
    IAnalyticsService analyticsService,
    IOptions<GoogleDriveOptions> options,
    ILogger<Program> logger,
    CancellationToken ct,
    int top = 25,
    int days = 14,
    bool includeBots = false) =>
{
    var authFailure = ValidateAdminSecret(context, options.Value, logger);
    if (authFailure is not null)
    {
        return authFailure;
    }

    IReadOnlyList<DriveFileDto> galleryItems;
    try
    {
        galleryItems = await driveService.GetGalleryImagesAsync(ct);
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Could not enrich analytics summary with Drive metadata.");
        galleryItems = Array.Empty<DriveFileDto>();
    }

    var summary = analyticsService.GetSummary(galleryItems, top, days, includeBots);
    return Results.Ok(summary);
};

app.MapGet("/api/drive-gallery/analytics", getAnalyticsSummaryHandler)
    .RequireCors("AdminCorsPolicy")
    .WithName("GetDriveGalleryAnalyticsSummary");

app.MapGet("/api/analytics", getAnalyticsSummaryHandler)
    .RequireCors("AdminCorsPolicy")
    .WithName("GetAnalyticsSummary");

// Cache invalidation endpoint (protected by X-Admin-Secret header)
app.MapPost("/api/drive-gallery/invalidate", (
    HttpContext context,
    IGoogleDriveService driveService,
    IOptions<GoogleDriveOptions> options,
    ILogger<Program> logger) =>
{
    var authFailure = ValidateAdminSecret(context, options.Value, logger);
    if (authFailure is not null)
    {
        return authFailure;
    }

    driveService.InvalidateCache();
    return Results.Ok(new
    {
        message = "Drive gallery cache invalidated successfully.",
        timestamp = DateTimeOffset.UtcNow
    });
})
.RequireCors("AdminCorsPolicy")
.WithName("InvalidateDriveGalleryCache");

app.Run();

// Partial program declaration for integration testing if needed
public partial class Program { }
