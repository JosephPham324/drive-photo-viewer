using System.Net;
using System.Net.Sockets;

namespace DriveGalleryApi.Services;

public interface IBotTrafficFilter
{
    bool IsAutomatedTraffic(string? userAgent, string? clientIp);
    bool IsCrawlerUserAgent(string? userAgent);
    bool IsCrawlerIp(string? clientIp);
    string? ClassifyAutomatedTraffic(string? userAgent, string? clientIp);
    string? ClassifyCrawlerUserAgent(string? userAgent);
    string? ClassifyCrawlerIp(string? clientIp);
}

/// <summary>
/// Identifies and categorizes automated link-preview unfurlers, social media crawlers,
/// search bots, and headless/CLI fetchers so analytics can hide them by default while
/// keeping detailed crawler activity inspectable on demand.
/// Configured via Analytics:IgnoredCidrs, Analytics:IgnoredUserAgents, and
/// Analytics:UseDefaultBotFilters (appsettings.json or environment variables).
/// </summary>
public sealed class BotTrafficFilter : IBotTrafficFilter
{
    private static readonly (string Cidr, string Category)[] DefaultCrawlerCidrs =
    [
        // Meta / Facebook / Messenger / Instagram / WhatsApp link-preview crawlers (AS32934)
        ("2a03:2880::/32", "Meta / Facebook"),
        ("31.13.24.0/21", "Meta / Facebook"),
        ("31.13.64.0/18", "Meta / Facebook"),
        ("66.220.144.0/20", "Meta / Facebook"),
        ("69.63.176.0/20", "Meta / Facebook"),
        ("69.171.224.0/19", "Meta / Facebook"),
        ("173.252.64.0/18", "Meta / Facebook"),

        // Googlebot / Google link previewers
        ("66.249.64.0/19", "Google"),

        // Twitter / X card crawlers
        ("199.16.156.0/22", "Twitter / X"),
        ("199.59.148.0/22", "Twitter / X")
    ];

    private static readonly (string Token, string Category)[] DefaultBotUserAgentTokens =
    [
        // Social & messaging link-preview unfurlers
        ("facebookexternalhit", "Meta / Facebook"),
        ("facebot", "Meta / Facebook"),
        ("meta-externalagent", "Meta / Facebook"),
        ("meta-externalfetcher", "Meta / Facebook"),
        ("whatsapp", "Meta / Facebook"),
        ("discordbot", "Discord"),
        ("telegrambot", "Telegram"),
        ("twitterbot", "Twitter / X"),
        ("slackbot", "Slack"),
        ("slack-imgproxy", "Slack"),
        ("linkedinbot", "Social Preview"),
        ("pinterest", "Social Preview"),
        ("snapchat", "Social Preview"),
        ("viber", "Social Preview"),
        ("kakaotalk", "Social Preview"),
        ("skypeuripreview", "Social Preview"),
        ("applebot", "Social Preview"),
        ("embedly", "Social Preview"),
        ("redditbot", "Social Preview"),
        ("mastodon", "Social Preview"),
        ("bluesky", "Social Preview"),
        ("zalo", "Social Preview"),
        ("line-poker", "Social Preview"),
        ("iframely", "Social Preview"),
        ("unfurl", "Social Preview"),

        // Search, AI, and generic bots / CLI fetchers
        ("googlebot", "Google"),
        ("bingbot", "Bot / Crawler"),
        ("yandexbot", "Bot / Crawler"),
        ("baiduspider", "Bot / Crawler"),
        ("duckduckbot", "Bot / Crawler"),
        ("ahrefsbot", "Bot / Crawler"),
        ("semrushbot", "Bot / Crawler"),
        ("mj12bot", "Bot / Crawler"),
        ("dotbot", "Bot / Crawler"),
        ("petalbot", "Bot / Crawler"),
        ("bytespider", "Bot / Crawler"),
        ("gptbot", "Bot / Crawler"),
        ("claudebot", "Bot / Crawler"),
        ("anthropic-ai", "Bot / Crawler"),
        ("ccbot", "Bot / Crawler"),
        ("crawler", "Bot / Crawler"),
        ("spider", "Bot / Crawler"),
        ("bot/", "Bot / Crawler"),
        ("bot;", "Bot / Crawler"),
        ("headlesschrome", "Bot / Crawler"),
        ("phantomjs", "Bot / Crawler"),
        ("curl/", "Bot / Crawler"),
        ("wget/", "Bot / Crawler"),
        ("python-requests", "Bot / Crawler"),
        ("httpx", "Bot / Crawler"),
        ("go-http-client", "Bot / Crawler"),
        ("axios/", "Bot / Crawler"),
        ("node-fetch", "Bot / Crawler"),
        ("okhttp", "Bot / Crawler"),
        ("libwww-perl", "Bot / Crawler"),
        ("scrapy", "Bot / Crawler"),
        ("lighthouse", "Bot / Crawler")
    ];

    private readonly (IPNetwork Network, string Category)[] _ignoredNetworks;
    private readonly (string Token, string Category)[] _ignoredUserAgentTokens;

    public BotTrafficFilter(IConfiguration configuration, ILogger<BotTrafficFilter> logger)
    {
        var useDefaults = configuration.GetValue("Analytics:UseDefaultBotFilters", true);

        var rawCidrs = new List<(string Cidr, string Category)>();
        if (useDefaults)
        {
            rawCidrs.AddRange(DefaultCrawlerCidrs);
        }
        foreach (var customCidr in ReadStringList(configuration, "Analytics:IgnoredCidrs"))
        {
            rawCidrs.Add((customCidr, "Filtered IP"));
        }

        var parsedNetworks = new List<(IPNetwork Network, string Category)>();
        var seenCidrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (raw, category) in rawCidrs)
        {
            if (!seenCidrs.Add(raw)) continue;

            if (TryParseNetwork(raw, out var network))
            {
                parsedNetworks.Add((network, category));
            }
            else
            {
                logger.LogWarning("Ignoring invalid CIDR/IP entry in Analytics:IgnoredCidrs: {Entry}", raw);
            }
        }
        _ignoredNetworks = parsedNetworks.ToArray();

        var rawTokens = new List<(string Token, string Category)>();
        if (useDefaults)
        {
            rawTokens.AddRange(DefaultBotUserAgentTokens);
        }
        foreach (var customToken in ReadStringList(configuration, "Analytics:IgnoredUserAgents"))
        {
            rawTokens.Add((customToken, "Bot / Crawler"));
        }

        var seenTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _ignoredUserAgentTokens = rawTokens
            .Where(t => !string.IsNullOrWhiteSpace(t.Token) && seenTokens.Add(t.Token))
            .ToArray();
    }

    public bool IsAutomatedTraffic(string? userAgent, string? clientIp)
        => ClassifyAutomatedTraffic(userAgent, clientIp) is not null;

    public bool IsCrawlerUserAgent(string? userAgent)
        => ClassifyCrawlerUserAgent(userAgent) is not null;

    public bool IsCrawlerIp(string? clientIp)
        => ClassifyCrawlerIp(clientIp) is not null;

    public string? ClassifyAutomatedTraffic(string? userAgent, string? clientIp)
        => ClassifyCrawlerIp(clientIp) ?? ClassifyCrawlerUserAgent(userAgent);

    public string? ClassifyCrawlerUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return null;
        }

        foreach (var (token, category) in _ignoredUserAgentTokens)
        {
            if (userAgent.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return category;
            }
        }

        return null;
    }

    public string? ClassifyCrawlerIp(string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(clientIp))
        {
            return null;
        }

        if (!IPAddress.TryParse(clientIp.Trim(), out var parsed))
        {
            return null;
        }

        if (parsed.IsIPv4MappedToIPv6)
        {
            parsed = parsed.MapToIPv4();
        }

        foreach (var (network, category) in _ignoredNetworks)
        {
            if (network.Contains(parsed))
            {
                return category;
            }
        }

        return null;
    }

    private static List<string> ReadStringList(IConfiguration configuration, string key)
    {
        var results = new List<string>();
        var section = configuration.GetSection(key);

        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            foreach (var part in section.Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                results.Add(part);
            }
        }

        foreach (var child in section.GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
            {
                results.Add(child.Value.Trim());
            }
        }

        return results;
    }

    private static bool TryParseNetwork(string raw, out IPNetwork network)
    {
        var trimmed = raw.Trim();
        if (IPNetwork.TryParse(trimmed, out network))
        {
            return true;
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            var prefixLength = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            network = new IPNetwork(ip, prefixLength);
            return true;
        }

        network = default;
        return false;
    }
}
