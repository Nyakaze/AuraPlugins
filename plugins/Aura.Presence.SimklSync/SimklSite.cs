using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aura.Presence.Sdk;

namespace Aura.Presence.SimklSync;

public sealed partial class SimklSite(SimklClient client, string folder, int percent) : IWatchSite
{
    private static readonly (string Bucket, string Activities)[] Kinds = [("shows", "tv_shows"), ("anime", "anime"), ("movies", "movies")];
    private static readonly string[] OtherIds = [MediaIdKeys.Imdb, MediaIdKeys.Tvdb];
    private static readonly Uri Home = new("https://simkl.com/");

    private readonly SemaphoreSlim _reading = new(1, 1);
    private readonly string _file = FileIn(folder);
    private Snapshot? _snapshot;

    public string Name => "Simkl";

    public bool AnimeOnly => false;

    public int WatchedPercent => percent;

    public static void Forget(string folder)
    {
        if (File.Exists(FileIn(folder)))
            File.Delete(FileIn(folder));
    }

    public async Task<IReadOnlyList<SiteEntry>> ReadAsync(CancellationToken cancellationToken)
    {
        await _reading.WaitAsync(cancellationToken);

        try
        {
            var known = Known();
            var activities = await client.ActivitiesAsync(cancellationToken);

            if (Text(activities, "all") is not { } all)
                return [];

            if (known?.All == all)
                return known.Entries;

            var removed = string.Join('|', Kinds.Select(kind => Text(Child(activities, kind.Activities), "removed_from_list")));
            List<SiteEntry> entries = [];

            if (known is null)
            {
                foreach (var (bucket, _) in Kinds)
                    entries.AddRange(EntriesIn(await client.AllItemsAsync(bucket, cancellationToken)));
            }
            else
            {
                var changed = EntriesIn(await client.ChangedItemsAsync(known.All, cancellationToken)).ToDictionary(entry => entry.Id);
                entries.AddRange(known.Entries.Select(entry => changed.Remove(entry.Id, out var newer) ? newer : entry));
                entries.AddRange(changed.Values);

                if (known.Removed != removed)
                {
                    var left = Items(await client.ItemIdsAsync(cancellationToken)).Select(item => IdOf(item.Media)).ToHashSet();
                    entries.RemoveAll(entry => !left.Contains(entry.Id));
                }
            }

            Keep(new Snapshot(all, removed, entries));

            return entries;
        }
        finally
        {
            _reading.Release();
        }
    }

    public async Task<IReadOnlyList<SiteEntry>> SearchAsync(string text, CancellationToken cancellationToken)
    {
        var found = await client.SearchAsync(text, cancellationToken);
        var listed = Known()?.Entries ?? [];

        return found.ValueKind is JsonValueKind.Array
            ? [.. found.EnumerateArray().Select(FoundEntry).Select(entry => listed.FirstOrDefault(known => known.Id == entry.Id) ?? entry)]
            : [];
    }

    public async Task<SiteEntry?> FindAsync(NowPlaying media, CancellationToken cancellationToken)
    {
        if (Match(await ReadAsync(cancellationToken), media) is { } listed)
            return listed;

        var anime = IsAnime(media);
        var ids = media.Ids.Where(id => (anime ? SimklSyncPlugin.AnimeIds : OtherIds).Contains(id.Key)).ToDictionary();

        if (ids.Count > 0)
            return new SiteEntry { Id = "", Title = media.Title, Url = Home, Kind = media.Kind, IsAnime = anime, Ids = ids, Year = media.Year };

        if (anime && media.Season > 1)
            return null;

        return (await SearchAsync(media.Title, cancellationToken)).FirstOrDefault(entry =>
            entry.OtherTitles.Prepend(entry.Title).Contains(media.Title, StringComparer.OrdinalIgnoreCase) &&
            entry.Kind == media.Kind && entry.IsAnime == anime && (media.Year is null || entry.Year == media.Year));
    }

    public async Task<SiteEntry> SaveAsync(SiteEntry entry, SiteChange change, CancellationToken cancellationToken)
    {
        SimklResult result;

        if (change.Watched.Count > 0)
        {
            result = await client.AddToHistoryAsync(HistoryOf(entry, change.Watched), cancellationToken);
        }
        else if (change.Status is { } status)
        {
            var item = ItemOf(entry);
            item["to"] = NameOf(status);
            result = await client.AddToListAsync(Body(entry, item), cancellationToken);
        }
        else
        {
            return entry;
        }

        if (result is SimklResult.NotFound)
            throw new SimklException($"Simkl didn't find {entry.Title} or its episodes.", 404, null);

        try
        {
            var list = await ReadAsync(cancellationToken);

            if (list.FirstOrDefault(listed => entry.Id.Length > 0 ? listed.Id == entry.Id : SharesId(listed, entry.Ids)) is { } saved)
                return saved;
        }
        catch (Exception) when (entry.Id.Length > 0 && !cancellationToken.IsCancellationRequested)
        {
        }

        return entry with
        {
            Status = change.Status ?? entry.Status,
            Progress = change.Progress ?? entry.Progress,
            LastWatched = change.Watched.LastOrDefault() ?? entry.LastWatched
        };
    }

    public async Task<IReadOnlyList<PastWatch>> PastAsync(DateTimeOffset? since, CancellationToken cancellationToken)
    {
        if (DateOf(await client.ActivitiesAsync(cancellationToken), "all") is not { } changed || changed <= since)
            return [];

        if (since is { } from)
            return DatesIn(await client.ChangedDatesAsync(from.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), cancellationToken));

        List<PastWatch> dates = [];

        foreach (var (bucket, _) in Kinds)
            dates.AddRange(DatesIn(await client.AllDatesAsync(bucket, cancellationToken)));

        return dates;
    }

    public SiteEntry Picked(string id, NowPlaying media) =>
        Known()?.Entries.FirstOrDefault(entry => entry.Id == id) ??
        new SiteEntry { Id = id, Title = media.Title, Url = Home, Kind = media.Kind, IsAnime = IsAnime(media) };

    public static SiteEntry? Match(IReadOnlyList<SiteEntry> list, NowPlaying media) => list.FirstOrDefault(entry => SharesId(entry, media.Ids));

    public static JsonObject HistoryOf(SiteEntry entry, IReadOnlyList<EpisodeRef> watched)
    {
        var item = ItemOf(entry);

        if (entry.Kind == MediaKind.Movie || watched.Count == 0)
            return Body(entry, item);

        if (entry.IsAnime || watched.Any(episode => episode.Season is null))
            item["episodes"] = Numbers(watched);
        else
            item["seasons"] = new JsonArray([.. watched.GroupBy(episode => episode.Season)
                .Select(season => new JsonObject { ["number"] = season.Key, ["episodes"] = Numbers(season) })]);

        return Body(entry, item);
    }

    private static JsonArray Numbers(IEnumerable<EpisodeRef> episodes) =>
        new([.. episodes.Select(episode => new JsonObject { ["number"] = episode.Number })]);

    private static JsonObject ItemOf(SiteEntry entry)
    {
        var ids = new JsonObject();

        if (int.TryParse(entry.Id, out var simkl))
        {
            ids[MediaIdKeys.Simkl] = simkl;
        }
        else
        {
            foreach (var (key, value) in entry.Ids)
                ids[key] = value;
        }

        return new JsonObject { ["title"] = entry.Title, ["ids"] = ids };
    }

    private static JsonObject Body(SiteEntry entry, JsonObject item) =>
        new() { [entry.IsAnime ? "anime" : entry.Kind == MediaKind.Movie ? "movies" : "shows"] = new JsonArray(item) };

    private static bool IsAnime(NowPlaying media) => media.IsAnime || SimklSyncPlugin.AnimeIds.Any(media.Ids.ContainsKey);

    private static bool SharesId(SiteEntry entry, IReadOnlyDictionary<string, string> ids) =>
        (entry.IsAnime ? SimklSyncPlugin.AnimeIds : OtherIds).Any(key => ids.TryGetValue(key, out var id) && entry.Ids.GetValueOrDefault(key) == id);

    private static string FileIn(string folder) => Path.Combine(folder, "list.json");

    private Snapshot? Known()
    {
        if (_snapshot is not null || !File.Exists(_file))
            return _snapshot;

        try
        {
            return _snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(_file));
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Keep(Snapshot snapshot)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(_file + ".new", JsonSerializer.Serialize(snapshot));
        File.Move(_file + ".new", _file, overwrite: true);
        _snapshot = snapshot;
    }

    private static List<SiteEntry> EntriesIn(JsonElement answer) => [.. Items(answer).Select(item => ListedEntry(item.Bucket, item.Item, item.Media))];

    private static IEnumerable<(string Bucket, JsonElement Item, JsonElement Media)> Items(JsonElement answer) =>
        from kind in Kinds
        let items = Child(answer, kind.Bucket)
        where items.ValueKind is JsonValueKind.Array
        from item in items.EnumerateArray()
        select (kind.Bucket, item, Child(item, "show") is { ValueKind: JsonValueKind.Object } show ? show : Child(item, "movie"));

    private static List<PastWatch> DatesIn(JsonElement answer) =>
        [.. Items(answer).SelectMany(item => DatesOf(item.Bucket == "anime", item.Item, IdOf(item.Media)))];

    private static IReadOnlyList<PastWatch> DatesOf(bool anime, JsonElement item, string id)
    {
        List<PastWatch> episodes =
        [
            .. from season in List(item, "seasons")
               from episode in List(season, "episodes")
               let number = Number(episode, "number")
               let at = DateOf(episode, "watched_at")
               where number is not null && at is not null
               select new PastWatch(id, new EpisodeRef(anime && Number(season, "number") is not 0 ? null : Number(season, "number"), number.Value), at.Value)
        ];

        return episodes.Count == 0 && Text(item, "status") == "completed" && DateOf(item, "last_watched_at") is { } last ? [new PastWatch(id, null, last)] : episodes;
    }

    private static IEnumerable<JsonElement> List(JsonElement element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    private static SiteEntry ListedEntry(string bucket, JsonElement item, JsonElement media)
    {
        var anime = bucket == "anime";

        return EntryOf(media, bucket == "shows" ? "tv" : bucket, bucket == "movies" || Text(item, "anime_type") == "movie") with
        {
            Status = StatusOf(Text(item, "status")),
            Progress = Number(item, "watched_episodes_count") ?? 0,
            Episodes = Number(item, "total_episodes_count") is > 0 and var total ? total : null,
            LastWatched = EpisodeOf(Text(item, "last_watched"), anime),
            Next = EpisodeOf(Text(item, "next_to_watch"), anime),
            ChangedAt = new[] { DateOf(item, "last_watched_at"), DateOf(item, "added_to_watchlist_at") }.Max()
        };
    }

    private static SiteEntry FoundEntry(JsonElement found)
    {
        var catalog = Text(found, "endpoint_type") ?? "tv";

        return EntryOf(found, catalog, catalog == "movies" || Text(found, "type") == "movie") with
        {
            Episodes = Number(found, "ep_count") is > 0 and var total ? total : null
        };
    }

    private static SiteEntry EntryOf(JsonElement media, string catalog, bool movie)
    {
        var id = IdOf(media);
        var title = Text(media, "title") ?? id;
        var ids = Child(media, "ids").EnumerateObject().Where(known => known.Value.ValueKind is JsonValueKind.String && known.Name != "slug")
            .ToDictionary(known => known.Name, known => known.Value.GetString()!);
        ids[MediaIdKeys.Simkl] = id;

        return new SiteEntry
        {
            Id = id,
            Title = title,
            OtherTitles = [.. new[] { Text(media, "title_en"), Text(media, "title_romaji") }.OfType<string>().Where(other => other != title).Distinct()],
            Url = new Uri(Home, $"{catalog}/{id}"),
            Kind = movie ? MediaKind.Movie : MediaKind.Episode,
            IsAnime = catalog == "anime",
            Ids = ids,
            PosterUrl = Text(media, "poster") is { Length: > 0 } poster ? $"https://wsrv.nl/?url=https://simkl.in/posters/{poster}_m.webp&output=jpg&q=90" : null,
            Year = Number(media, "year")
        };
    }

    private static string IdOf(JsonElement media)
    {
        var ids = Child(media, "ids");

        return (Number(ids, "simkl") ?? Number(ids, "simkl_id"))?.ToString(CultureInfo.InvariantCulture) ??
               throw new SimklException("Simkl sent a title without its id.", 502, null);
    }

    private static EpisodeRef? EpisodeOf(string? marker, bool anime) =>
        marker is not null && Marker().Match(marker) is { Success: true } match
            ? new EpisodeRef(!anime && match.Groups["season"] is { Success: true } season ? int.Parse(season.Value) : null, int.Parse(match.Groups["episode"].Value))
            : null;

    [GeneratedRegex(@"^(?:S(?<season>\d{1,4}))?E(?<episode>\d{1,6})$")]
    private static partial Regex Marker();

    private static WatchStatus? StatusOf(string? status) => status switch
    {
        "watching" => WatchStatus.Watching,
        "plantowatch" => WatchStatus.Planning,
        "hold" => WatchStatus.Paused,
        "completed" => WatchStatus.Completed,
        "dropped" or "notinteresting" => WatchStatus.Dropped,
        _ => null
    };

    private static string NameOf(WatchStatus status) => status switch
    {
        WatchStatus.Planning => "plantowatch",
        WatchStatus.Paused => "hold",
        WatchStatus.Completed => "completed",
        WatchStatus.Dropped => "dropped",
        _ => "watching"
    };

    private static DateTimeOffset? DateOf(JsonElement element, string name) =>
        DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind is JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Number(JsonElement element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : null;

    private sealed record Snapshot(string All, string Removed, IReadOnlyList<SiteEntry> Entries);
}
