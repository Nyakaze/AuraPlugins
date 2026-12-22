using System.Text.Json;
using System.Text.RegularExpressions;

namespace Aura.Presence.Aion2;

public sealed record Aion2Identity(string Name, Aion2Self? Self);

public sealed record Aion2Match(string Id, int ServerId, string Region, string Name, int? ClassId, string? CharKey)
{
    public Uri Page => new($"https://aion2.plaync.com/en-us/characters/{ServerId}/{Uri.EscapeDataString(Id)}?region={Uri.EscapeDataString(Region)}");
}

public sealed record Aion2Character(string Name, int Level, string ClassName, string ServerName, Uri? Page)
{
    private static readonly string[] ClassNames =
        ["Gladiator", "Templar", "Ranger", "Assassin", "Spiritmaster", "Sorcerer", "Cleric", "Chanter", "", "", "Brawler"];

    private static readonly HashSet<string> Classes =
        ["gladiator", "templar", "assassin", "ranger", "sorcerer", "elementalist", "cleric", "chanter", "fighter"];

    public static Aion2Character? Playing(Aion2Self? self, Aion2Character? site) => self is null
        ? site
        : new Aion2Character(self.Name, Math.Max(self.Level, site?.Level ?? 0),
            self.ClassId >= 5 && ClassNames.ElementAtOrDefault((self.ClassId - 5) / 4) is { Length: > 0 } known ? known : site?.ClassName ?? "",
            site?.ServerName ?? "", site?.Page);

    public string? ClassIconUrl =>
        ClassName.ToLowerInvariant() switch { "spiritmaster" => "elementalist", "brawler" => "fighter", var name => name } is var icon &&
        Classes.Contains(icon)
            ? $"https://assets.playnccdn.com/static-aion2/characters/img/class/class_icon_{icon}.png"
            : null;
}

public sealed partial class Aion2Site : IDisposable
{
    public static readonly string[] Regions = ["eu", "nae", "naw", "la", "as"];

    private static readonly string GameData = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AION2");

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<IReadOnlyList<Aion2Match>> SearchAsync(string name, CancellationToken token)
    {
        var found = new List<Aion2Match>();

        foreach (var region in Regions)
            found.AddRange(ParseSearch(await _http.GetStringAsync(
                $"https://api-search.plaync.com/aion2global/search/v2/character?keyword={Uri.EscapeDataString(name)}&region={region}&localeInfo=en-US&page=1&size=100",
                token)));

        return found;
    }

    public async Task<Aion2Character?> CharacterAsync(Aion2Match match, CancellationToken token) =>
        ParseProfile(await _http.GetStringAsync(
            $"https://aion2.plaync.com/api/character/info?lang=en-US&characterId={Uri.EscapeDataString(match.Id)}&serverId={match.ServerId}&region={Uri.EscapeDataString(match.Region)}",
            token), match);

    public static IReadOnlySet<string> CachedPortraits(string gameData) =>
        Directory.Exists(gameData)
            ? Directory.EnumerateDirectories(gameData, "Saved*")
                .Select(saved => Path.Combine(saved, "PersistentDownloadDir", "ProfileImages"))
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*_*_*.png"))
                .Select(file => string.Join('_', Path.GetFileName(file).Split('_').Take(2)))
                .ToHashSet()
            : new HashSet<string>();

    public static IReadOnlySet<string> CachedPortraits() => CachedPortraits(GameData);

    public static Aion2Match? Pick(string name, IEnumerable<Aion2Match> found, Aion2Self? self, IReadOnlySet<string> portraits)
    {
        var named = found.Where(match => match.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        if (self is not null)
            return named.FirstOrDefault(match => match.ServerId == self.ServerId && match.ClassId == self.ClassId);

        var servers = portraits.Select(portrait => portrait.Split('_')[0]).ToHashSet();

        foreach (var narrowed in new[]
                 {
                     named.Where(match => portraits.Contains($"{match.ServerId}_{match.CharKey}")).ToList(),
                     named.Where(match => servers.Contains(match.ServerId.ToString())).ToList(),
                     named
                 })
        {
            if (narrowed.Count == 1)
                return narrowed[0];
        }

        return null;
    }

    public static IReadOnlyList<Aion2Match> ParseSearch(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray().Select(Match).OfType<Aion2Match>()]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static Aion2Character? ParseProfile(string json, Aion2Match match)
    {
        try
        {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Object &&
                   Text(profile, "characterName") is { } name && Text(profile, "className") is { } className &&
                   profile.TryGetProperty("characterLevel", out var level) && level.TryGetInt32(out var number)
                ? new Aion2Character(name, number, className, Text(profile, "serverName") ?? "", match.Page)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();

    private static Aion2Match? Match(JsonElement item) =>
        Text(item, "characterId") is { } id && Text(item, "name") is { } name && Text(item, "region") is { } region &&
        item.TryGetProperty("serverId", out var server) && server.TryGetInt32(out var serverId)
            ? new Aion2Match(Uri.UnescapeDataString(id), serverId, region, Tags().Replace(name, ""),
                item.TryGetProperty("pcId", out var pc) && pc.TryGetInt32(out var classId) ? classId : null,
                CharKey().Match(Text(item, "profileImageUrl") ?? "") is { Success: true } key ? key.Groups[1].Value : null)
            : null;

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"[?&]charKey=(\d+)")]
    private static partial Regex CharKey();
}
