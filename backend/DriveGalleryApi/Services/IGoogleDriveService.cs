using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public interface IGoogleDriveService
{
    Task<IReadOnlyList<DriveFileDto>> GetGalleryImagesAsync(CancellationToken cancellationToken = default);
    Task StreamVideoAsync(string fileId, HttpContext httpContext, CancellationToken cancellationToken = default);
    void InvalidateCache();
}
