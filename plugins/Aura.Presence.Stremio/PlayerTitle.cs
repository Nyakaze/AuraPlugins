using System.Globalization;
using System.Text.RegularExpressions;

namespace Aura.Presence.Stremio;

public sealed partial record PlayerTitle(string Show, string? EpisodeName, int Season, int Episode)
{
    private const string Separator = " - ";

    public static PlayerTitle? Parse(string? text)
    {
        if (text is null || SeasonEpisode().Match(text) is not { Success: true } match)
            return null;

        var head = text[..match.Index].Trim();
        var dash = head.IndexOf(Separator, StringComparison.Ordinal);
        var name = dash < 0 ? null : head[(dash + Separator.Length)..].Trim();

        return new PlayerTitle(dash < 0 ? head : head[..dash].Trim(), string.IsNullOrEmpty(name) ? null : name,
            int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"\((\d{1,3})x(\d{1,4})\)\s*$")]
    private static partial Regex SeasonEpisode();
}
