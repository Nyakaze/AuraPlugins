using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Aura.Presence.SerienStream;

public static partial class SerienStreamPage
{
    public static (string Slug, int Season, int Episode)? Episode(Uri url) =>
        EpisodePath().Match(url.AbsolutePath) is { Success: true } match
            ? (match.Groups[1].Value, Number(match.Groups[2].Value), Number(match.Groups[3].Value))
            : null;

    public static string? ShowName(string? html) =>
        html is not null && Heading().Match(html) is { Success: true } match ? Text(match.Groups[1].Value) : null;

    public static string? EpisodeTitle(string? html, int season, int episode) =>
        html is not null && Regex.Match(html, $@">\s*S0*{season}E0*{episode}:\s*([^<]+)<") is { Success: true } match
            ? Text(match.Groups[1].Value)
            : null;

    public static string? ImdbId(string? html) =>
        html is not null && ImdbLink().Match(html) is { Success: true } match ? match.Groups[1].Value : null;

    public static string? ScriptPath(string? html) =>
        html is not null && Script().Match(html) is { Success: true } match ? match.Groups[1].Value : null;

    public static IReadOnlyList<string> Hosts(string? script) =>
        script is null ? [] : [.. MirrorUrl().Matches(script).Select(match => match.Groups[1].Value.ToLowerInvariant()).Distinct()];

    public static string NameFromSlug(string slug) =>
        string.Join(' ', slug.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    private static int Number(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);

    private static string? Text(string html) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, "")), " ").Trim() is { Length: > 0 } text ? text : null;

    [GeneratedRegex(@"^/serie/([^/]+)/staffel-(\d+)/episode-(\d+)/?$")]
    private static partial Regex EpisodePath();

    [GeneratedRegex(@"<h1[^>]*>(.*?)</h1>", RegexOptions.Singleline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"imdb\.com/title/(tt\d+)")]
    private static partial Regex ImdbLink();

    [GeneratedRegex(@"<script[^>]+src=""([^""]+\.js)""")]
    private static partial Regex Script();

    [GeneratedRegex(@"url:""https?://([^""/:]+)")]
    private static partial Regex MirrorUrl();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
