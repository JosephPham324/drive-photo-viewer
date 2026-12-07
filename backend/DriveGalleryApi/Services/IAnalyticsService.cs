using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public interface IAnalyticsService
{
    bool TryRecordEvent(string fileId, string eventType, string? clientIp = null, string? botCategory = null);
    AnalyticsSummaryResponse GetSummary(IReadOnlyList<DriveFileDto> galleryItems, int topCount = 25, int days = 14, bool includeBots = false);
}
