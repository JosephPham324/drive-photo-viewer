using DriveGalleryApi.Models;

namespace DriveGalleryApi.Services;

public static class MockGalleryProvider
{
    public static IReadOnlyList<DriveFileDto> GetSamplePhotos()
    {
        return new List<DriveFileDto>
        {
            new(
                Id: "mock-1",
                Name: "Mountain Alpine Lake.jpg",
                Description: "Crystal clear glacier lake reflection at dawn #mountains #lake #nature #landscape",
                Tags: new[] { "mountains", "lake", "nature", "landscape" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-2),
                Width: 3840,
                Height: 2160,
                ThumbnailUrl: "https://images.unsplash.com/photo-1506744038136-46273834b3fb?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1506744038136-46273834b3fb?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-2",
                Name: "Golden Coastal Sunset.jpg",
                Description: "Sunset over rocky ocean cliffs #sunset #ocean #coastal #travel",
                Tags: new[] { "sunset", "ocean", "coastal", "travel" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-5),
                Width: 2560,
                Height: 1440,
                ThumbnailUrl: "https://images.unsplash.com/photo-1507525428034-b723cf961d3e?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1507525428034-b723cf961d3e?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-3",
                Name: "Misty Pine Forest.jpg",
                Description: "Early morning fog rising through redwoods #forest #fog #outdoors #nature",
                Tags: new[] { "forest", "fog", "outdoors", "nature" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-7),
                Width: 3000,
                Height: 2000,
                ThumbnailUrl: "https://images.unsplash.com/photo-1448375240586-882707db888b?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1448375240586-882707db888b?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-4",
                Name: "Urban Neon Nights.jpg",
                Description: "Cyberpunk street reflections after rain #city #architecture #night #street",
                Tags: new[] { "city", "architecture", "night", "street" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-12),
                Width: 2048,
                Height: 1365,
                ThumbnailUrl: "https://images.unsplash.com/photo-1514565131-fce0801e5785?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1514565131-fce0801e5785?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-5",
                Name: "Desert Sand Dunes.jpg",
                Description: "Golden hour winds carving patterns into the Sahara #desert #landscape #minimal #travel",
                Tags: new[] { "desert", "landscape", "minimal", "travel" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-15),
                Width: 3840,
                Height: 2560,
                ThumbnailUrl: "https://images.unsplash.com/photo-1509316975850-ff9c5deb0cd9?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1509316975850-ff9c5deb0cd9?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-6",
                Name: "Gothic Cathedral Arch.jpg",
                Description: "Classical cathedral geometry and stained glass light #architecture #heritage #history",
                Tags: new[] { "architecture", "heritage", "history" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-20),
                Width: 2400,
                Height: 3600,
                ThumbnailUrl: "https://images.unsplash.com/photo-1548625361-19597ec59b58?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1548625361-19597ec59b58?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-7",
                Name: "Nordic Winter Cabin.jpg",
                Description: "Snow covered cabin under northern aurora lights #winter #aurora #travel #mountains",
                Tags: new[] { "winter", "aurora", "travel", "mountains" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-25),
                Width: 3200,
                Height: 2133,
                ThumbnailUrl: "https://images.unsplash.com/photo-1517411032315-54ef2cb783bb?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1517411032315-54ef2cb783bb?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-8",
                Name: "Tropical Waterfall Haven.jpg",
                Description: "Hidden jungle cascade surrounded by ferns #nature #waterfall #tropical #travel",
                Tags: new[] { "nature", "waterfall", "tropical", "travel" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-30),
                Width: 2800,
                Height: 1867,
                ThumbnailUrl: "https://images.unsplash.com/photo-1432405972618-c60b0225b8f9?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://images.unsplash.com/photo-1432405972618-c60b0225b8f9?w=1600&auto=format&fit=crop&q=90"
            ),
            new(
                Id: "mock-9",
                Name: "Ocean Waves Loop.gif",
                Description: "Animated ocean waves crashing on the shore #ocean #gif #nature #loop",
                Tags: new[] { "ocean", "gif", "nature", "loop" },
                CreatedTime: DateTimeOffset.UtcNow.AddDays(-1),
                Width: 480,
                Height: 270,
                ThumbnailUrl: "https://media.giphy.com/media/v1.Y2lkPTc5MGI3NjExbzB6NWRwN2N0cGRoN3F4azZ4eTNlYnE0em94a3A2b2V0MTR2dXl5eCZlcD12MV9pbnRlcm5hbF9naWZfYnlfaWQmY3Q9Zw/10UeedrT5MIfPG/giphy.gif",
                FullUrl: "https://media.giphy.com/media/v1.Y2lkPTc5MGI3NjExbzB6NWRwN2N0cGRoN3F4azZ4eTNlYnE0em94a3A2b2V0MTR2dXl5eCZlcD12MV9pbnRlcm5hbF9naWZfYnlfaWQmY3Q9Zw/10UeedrT5MIfPG/giphy.gif",
                MimeType: "image/gif",
                MediaType: "gif"
            ),
            new(
                Id: "mock-10",
                Name: "Big Buck Bunny Clip.mp4",
                Description: "Sample HD video playback test #video #animation #nature",
                Tags: new[] { "video", "animation", "nature" },
                CreatedTime: DateTimeOffset.UtcNow.AddHours(-12),
                Width: 1280,
                Height: 720,
                ThumbnailUrl: "https://images.unsplash.com/photo-1536440136628-849c177e76a1?w=600&auto=format&fit=crop&q=80",
                FullUrl: "https://commondatastorage.googleapis.com/gtv-videos-bucket/sample/ForBiggerBlazes.mp4",
                MimeType: "video/mp4",
                MediaType: "video",
                DurationMillis: 15000
            )
        };
    }
}
