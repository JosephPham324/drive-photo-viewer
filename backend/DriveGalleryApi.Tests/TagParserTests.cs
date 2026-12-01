using DriveGalleryApi.Services;
using Xunit;

namespace DriveGalleryApi.Tests;

public class TagParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseTags_NullOrEmpty_ReturnsEmptyArray(string? description)
    {
        var result = TagParser.ParseTags(description);
        Assert.Empty(result);
    }

    [Fact]
    public void ParseTags_PlainTextWithoutTags_ReturnsEmptyArray()
    {
        var description = "A simple photo without any special tags or commas";
        var result = TagParser.ParseTags(description);
        Assert.Empty(result);
    }

    [Fact]
    public void ParseTags_Hashtags_ExtractsCleanTags()
    {
        var description = "Vacation in Hawaii #beach #Sunset #tropical_island #hawaii-2024";
        var result = TagParser.ParseTags(description);

        Assert.Equal(4, result.Length);
        Assert.Contains("beach", result);
        Assert.Contains("sunset", result);
        Assert.Contains("tropical_island", result);
        Assert.Contains("hawaii-2024", result);
    }

    [Fact]
    public void ParseTags_Hashtags_DeduplicatesCaseInsensitively()
    {
        var description = "#Nature #nature #NATURE #Forest";
        var result = TagParser.ParseTags(description);

        Assert.Equal(2, result.Length);
        Assert.Contains("nature", result);
        Assert.Contains("forest", result);
    }

    [Fact]
    public void ParseTags_CommaSeparated_ExtractsTags()
    {
        var description = "landscape, mountains, snowy peak, sunrise";
        var result = TagParser.ParseTags(description);

        Assert.Equal(4, result.Length);
        Assert.Equal("landscape", result[0]);
        Assert.Equal("mountains", result[1]);
        Assert.Equal("snowy peak", result[2]);
        Assert.Equal("sunrise", result[3]);
    }

    [Fact]
    public void ParseTags_TagsPrefixWithCommas_ExtractsTags()
    {
        var description = "Beautiful morning hike\nTags: outdoors, adventure, hiking";
        var result = TagParser.ParseTags(description);

        Assert.Equal(3, result.Length);
        Assert.Contains("outdoors", result);
        Assert.Contains("adventure", result);
        Assert.Contains("hiking", result);
    }
}
