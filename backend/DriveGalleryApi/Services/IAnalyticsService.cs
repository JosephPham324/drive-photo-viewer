using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public interface IAnalyticsService
{
    bool TryRecordEvent(string fileId, string eventType, string? clientIp = null);
    AnalyticsSummaryResponse GetSummary(IReadOnlyList<DriveFileDto> galleryItems, int topCount = 25, int days = 14);
}
