using System.Globalization;
using System.Text.RegularExpressions;

namespace Aura.Presence.Aion2;

public enum Aion2Phase
{
    Starting,
    Lobby,
    InGame
}

public sealed record Aion2Place(Aion2Phase Phase, int? MapId, DateTimeOffset Since);

public static partial class Aion2Log
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NCSOFT", "NccrData", "com.ncsoft.aion2global");

    private static readonly Dictionary<int, string> Named = new()
    {
        [60000] = "Krao Cave",
        [60001] = "Urugugu Canyon",
        [60002] = "Fire Temple",
        [60003] = "Draupnir",
        [60007] = "Vakron Sky Island",
        [60009] = "Ferocious Horn Den",
        [91004] = "Depository of Fates"
    };

    public static string? Newest(string folder, DateTime createdSince) =>
        Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles("*.breadcrumb.log")
                .Where(file => file.CreationTimeUtc >= createdSince)
                .MaxBy(file => file.CreationTimeUtc)?.FullName
            : null;

    public static string[] ReadLines(string path) =>
        ReadText(path).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }

    public static Aion2Place? Read(IEnumerable<string> lines)
    {
        Aion2Place? place = null;
        int? lastMap = null;

        foreach (var line in lines)
        {
            if (FlowLine().Match(line) is not { Success: true } match ||
                !DateTimeOffset.TryParse(Offset().Replace(match.Groups["at"].Value, "$1:$2"), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var at))
                continue;

            if (match.Groups["map"].Success)
                lastMap = int.Parse(match.Groups["map"].Value, CultureInfo.InvariantCulture);

            Aion2Place? next = match.Groups["target"].Value switch
            {
                "Title" or "Logined" or "PlatformLogined" => new(Aion2Phase.Starting, null, at),
                "Lobby" => new(Aion2Phase.Lobby, null, at),
                "LoadComplete" or "Ingame" when lastMap is not null => new(Aion2Phase.InGame, lastMap, at),
                _ => null
            };

            if (next is not null && (place?.Phase != next.Phase || place.MapId != next.MapId))
                place = next;
        }

        return place;
    }

    public static DateTimeOffset? Entered(IEnumerable<string> lines) =>
        lines.Select(line => EnteredLine().Match(line)).LastOrDefault(match => match.Success) is { } entered &&
        DateTimeOffset.TryParse(Offset().Replace(entered.Groups["at"].Value, "$1:$2"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at
            : null;

    public static string Where(int? mapId, IReadOnlyDictionary<int, string>? dungeons = null) => mapId switch
    {
        20 or 23 or >= 503000 and < 505000 => "In the Abyss",
        50 => "At Home",
        60 or 61 => "In the Arena",
        200003 => "In Nightmare",
        500030 => "Shugo Festival: Nyerk Shooter",
        500031 or 500032 => "In a Dimensional Invasion",
        500033 => "Dimensional Invasion: Incursion of the Spirits",
        500037 => "Shugo Festival: Jump Jump",
        900002 => "In Odylium Repository",
        { } map when dungeons?.GetValueOrDefault(map) is { } name => $"In {name}",
        { } map when Named.GetValueOrDefault(map / 10) is { } name => $"In {name}",
        >= 140000 and < 200000 or >= 300000 and < 500000 => "In a Dungeon",
        >= 100000 and < 300000 or >= 800000 and < 900000 => "On a Quest",
        >= 500000 and < 600000 => "At the Shugo Festival",
        >= 600050 and < 600070 => "In a Transcendence Dungeon",
        >= 600000 and < 700000 => "In a Party Dungeon",
        >= 900000 and < 910000 => "In the Unknown Fissure",
        >= 910000 and < 920000 => "In an Ascension Trial",
        _ => "Exploring Atreia"
    };

    public static void LearnDungeons(IEnumerable<string> lines, IDictionary<int, string> dungeons)
    {
        int? map = null;

        foreach (var line in lines)
        {
            if (FlowLine().Match(line) is { Success: true } flow && flow.Groups["map"].Success)
                map = int.Parse(flow.Groups["map"].Value, CultureInfo.InvariantCulture);
            else if (map is { } current && Where(current) == "In a Dungeon" && Cleared().Match(line) is { Success: true } cleared &&
                     !cleared.Groups["name"].Value.Contains('.'))
                dungeons[current] = cleared.Groups["name"].Value;
        }
    }

    [GeneratedRegex(@"^\[(?<at>[^\]]+)\] \[\d+\] Flow\.\w+\.(?<target>\w+)(?:\.Map\((?<map>\d+)\))?")]
    private static partial Regex FlowLine();

    [GeneratedRegex(@"^\[(?<at>[^\]]+)\] \[\d+\] Flow\.(?:SelectCharacterInLobby|ChangeCharacter)\.LoadComplete")]
    private static partial Regex EnteredLine();

    [GeneratedRegex(@"^\[[^\]]+\] \[\d+\] Dungeon\.(?<name>.+)\.Clear$")]
    private static partial Regex Cleared();

    [GeneratedRegex(@"([+-]\d\d)(\d\d)$")]
    private static partial Regex Offset();
}
