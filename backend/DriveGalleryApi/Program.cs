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

// Register Google Drive Service
builder.Services.AddScoped<IGoogleDriveService, GoogleDriveService>();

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

    // Admin policy for cache invalidation
    options.AddPolicy("AdminCorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("POST", "OPTIONS")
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

// Gallery images endpoint (cached 5m by default; ?refresh=true bypasses cache)
app.MapGet("/api/drive-gallery", async (
    IGoogleDriveService driveService,
    ILogger<Program> logger,
    CancellationToken ct,
    bool refresh = false) =>
{
    try
    {
        if (refresh)
        {
            driveService.InvalidateCache();
        }

        var images = await driveService.GetGalleryImagesAsync(ct);
        return Results.Ok(images);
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

// Cache invalidation endpoint (protected by X-Admin-Secret header)
app.MapPost("/api/drive-gallery/invalidate", (
    HttpContext context,
    IGoogleDriveService driveService,
    IOptions<GoogleDriveOptions> options,
    ILogger<Program> logger) =>
{
    var expectedSecret = options.Value.AdminSecret;
    if (string.IsNullOrWhiteSpace(expectedSecret))
    {
        logger.LogWarning("Cache invalidation requested but GoogleDrive:AdminSecret is not configured.");
        return Results.Json(
            new { error = "Unauthorized", message = "Admin secret is not configured on the server." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    if (!context.Request.Headers.TryGetValue("X-Admin-Secret", out var providedSecret) ||
        string.IsNullOrEmpty(providedSecret))
    {
        logger.LogWarning("Cache invalidation rejected: Missing X-Admin-Secret header.");
        return Results.Json(
            new { error = "Unauthorized", message = "Missing X-Admin-Secret header." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    // Constant-time byte comparison to prevent timing attacks
    var expectedBytes = Encoding.UTF8.GetBytes(expectedSecret);
    var providedBytes = Encoding.UTF8.GetBytes(providedSecret.ToString());

    if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
    {
        logger.LogWarning("Cache invalidation rejected: Invalid X-Admin-Secret header.");
        return Results.Json(
            new { error = "Unauthorized", message = "Invalid secret." },
            statusCode: StatusCodes.Status401Unauthorized);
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
