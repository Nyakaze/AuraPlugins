using System.Globalization;
using Aura.Presence.Sdk;

namespace Aura.Presence.MyAnimeListSync;

public sealed class MyAnimeListSite(MyAnimeListAccount account, Func<NowPlaying, CancellationToken, Task<int?>> resolve, int percent) : IWatchSite
{
    private const int ShortestSearch = 3;

    public string Name => "MyAnimeList";

    public bool AnimeOnly => true;

    public int WatchedPercent => percent;

    public async Task<IReadOnlyList<SiteEntry>> ReadAsync(CancellationToken cancellationToken) =>
        [.. (await account.ListAsync(cancellationToken)).Select(EntryOf)];

    public async Task<IReadOnlyList<SiteEntry>> SearchAsync(string text, CancellationToken cancellationToken) =>
        text.Trim().Length < ShortestSearch ? [] : [.. (await account.SearchAsync(text.Trim(), cancellationToken)).Select(EntryOf)];

    public async Task<SiteEntry?> FindAsync(NowPlaying media, CancellationToken cancellationToken) =>
        await resolve(media, cancellationToken) is { } id && await account.AnimeAsync(id, cancellationToken) is { } anime ? EntryOf(anime) : null;

    public async Task<SiteEntry> SaveAsync(SiteEntry entry, SiteChange change, CancellationToken cancellationToken)
    {
        var id = int.Parse(entry.Id, CultureInfo.InvariantCulture);
        var anime = await account.AnimeAsync(id, cancellationToken) ?? throw new MalException($"MyAnimeList has no anime {id}.", 404);
        var wanted = change.Progress ?? (change.Status == WatchStatus.Completed ? anime.Episodes : null);
        var watched = wanted > (anime.Watched ?? 0) ? wanted : null;
        var finishes = anime.Rewatching && change.Status == WatchStatus.Completed;
        var status = IsRewatch(anime) && change.Status == WatchStatus.Watching ? null : change.Status is { } next ? NameOf(next) : null;

        if (watched is null && status is null)
            return EntryOf(anime);

        return EntryOf(await account.SaveAsync(anime, watched, status, finishes ? false : null, finishes ? anime.Rewatched + 1 : null, cancellationToken));
    }

    public static SiteEntry EntryOf(MalAnime anime)
    {
        var id = anime.Id.ToString(CultureInfo.InvariantCulture);

        return new SiteEntry
        {
            Id = id,
            Title = anime.English ?? anime.Title,
            OtherTitles = anime.English is null || anime.English == anime.Title ? [] : [anime.Title],
            Url = new Uri($"https://myanimelist.net/anime/{id}"),
            Kind = anime.MediaType == "movie" ? MediaKind.Movie : MediaKind.Episode,
            IsAnime = true,
            Ids = new Dictionary<string, string> { [MediaIdKeys.MyAnimeList] = id },
            PosterUrl = anime.PosterUrl,
            Year = anime.Year,
            Status = IsRewatch(anime) ? WatchStatus.Watching : StatusOf(anime.Status),
            Progress = anime.Watched ?? 0,
            Episodes = anime.Episodes,
            ChangedAt = anime.ChangedAt,
            FinishedOn = anime.Status == "completed" ? anime.FinishedOn : null
        };
    }

    private static bool IsRewatch(MalAnime anime) => anime is { Rewatching: true, Status: "completed" };

    private static WatchStatus? StatusOf(string? status) => status switch
    {
        "watching" => WatchStatus.Watching,
        "plan_to_watch" => WatchStatus.Planning,
        "on_hold" => WatchStatus.Paused,
        "completed" => WatchStatus.Completed,
        "dropped" => WatchStatus.Dropped,
        _ => null
    };

    private static string NameOf(WatchStatus status) => status switch
    {
        WatchStatus.Planning => "plan_to_watch",
        WatchStatus.Paused => "on_hold",
        WatchStatus.Completed => "completed",
        WatchStatus.Dropped => "dropped",
        _ => "watching"
    };
}
