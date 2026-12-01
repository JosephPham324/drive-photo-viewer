using System.Text.RegularExpressions;

namespace DriveGalleryApi.Services;

public static class TagParser
{
    private static readonly Regex HashtagRegex = new(@"(?<!\w)#([a-zA-Z0-9_\-]+)", RegexOptions.Compiled);
    private static readonly Regex TagsPrefixRegex = new(@"(?:^|\n)\s*tags?\s*:\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>
    /// Parses tags from the image description.
    /// Supports #hashtags (e.g. #nature #sunset) or comma-separated lists (e.g. "nature, sunset").
    /// Returns an empty array if no tags are identified.
    /// </summary>
    public static string[] ParseTags(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return Array.Empty<string>();
        }

        // 1. Look for #hashtags anywhere in the description
        var hashtagMatches = HashtagRegex.Matches(description);
        if (hashtagMatches.Count > 0)
        {
            return hashtagMatches
                .Select(m => m.Groups[1].Value.Trim().ToLowerInvariant())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        // 2. Look for "Tags: tag1, tag2" prefix or comma-separated values
        string targetText = description;
        var prefixMatch = TagsPrefixRegex.Match(description);
        if (prefixMatch.Success)
        {
            targetText = prefixMatch.Groups[1].Value;
        }

        if (targetText.Contains(','))
        {
            var commaTags = targetText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.Trim().ToLowerInvariant())
                // Strip any leading '#' if someone wrote "Tags: #foo, #bar"
                .Select(t => t.StartsWith('#') ? t[1..] : t)
                .Where(t => !string.IsNullOrWhiteSpace(t) && t.Length <= 50)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (commaTags.Length > 0)
            {
                return commaTags;
            }
        }

        return Array.Empty<string>();
    }
}
