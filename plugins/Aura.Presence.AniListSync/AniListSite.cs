using System.Globalization;
using Aura.Presence.Sdk;
using Aura.Presence.Services.AniList;

namespace Aura.Presence.AniListSync;

public sealed class AniListSite(AniListAccount account, AniListRepeat repeat, Func<NowPlaying, CancellationToken, Task<int?>> resolve, int percent) : IWatchSite
{
    private const string Rewatching = "REPEATING";

    private int? _userId;

    public string Name => "AniList";

    public bool AnimeOnly => true;

    public int WatchedPercent => percent;

    public async Task<IReadOnlyList<SiteEntry>> ReadAsync(CancellationToken cancellationToken)
    {
        _userId ??= (await account.ViewerAsync(cancellationToken)).Id;

        return [.. (await account.ListAsync(_userId.Value, cancellationToken)).Select(EntryOf)];
    }

    public async Task<IReadOnlyList<SiteEntry>> SearchAsync(string text, CancellationToken cancellationToken) =>
        [.. (await account.SearchAsync(text, cancellationToken)).Select(EntryOf)];

    public async Task<SiteEntry?> FindAsync(NowPlaying media, CancellationToken cancellationToken) =>
        await resolve(media, cancellationToken) is { } id && await account.FindAsync(id, cancellationToken) is { } found ? EntryOf(found) : null;

    public async Task<SiteEntry> SaveAsync(SiteEntry entry, SiteChange change, CancellationToken cancellationToken)
    {
        var id = int.Parse(entry.Id, CultureInfo.InvariantCulture);
        var current = await account.FindAsync(id, cancellationToken) ?? throw new AniListException($"AniList has no anime {id}.", 404);
        var (total, at, listed) = (current.Entry.Episodes, current.Entry.Progress ?? 0, current.Entry.Status);
        var wanted = change.Progress ?? (change.Status == WatchStatus.Completed ? total : null);
        var progress = wanted > at ? wanted : null;

        if (listed == Rewatching && change.Status == WatchStatus.Completed)
        {
            await repeat.FinishAsync(id, progress ?? at, cancellationToken);

            return EntryOf(current.With(progress ?? at, "COMPLETED"));
        }

        var status = listed == Rewatching && change.Status is WatchStatus.Watching ? null : change.Status is { } next ? NameOf(next) : null;

        if (progress is null && status is null)
            return EntryOf(current);

        var (savedAt, savedAs) = await account.SaveAsync(id, progress, status, cancellationToken);

        return EntryOf(current.With(savedAt, savedAs));
    }

    public static SiteEntry EntryOf(AniListListed listed)
    {
        var id = listed.Entry.MediaId.ToString(CultureInfo.InvariantCulture);
        var ids = new Dictionary<string, string> { [MediaIdKeys.AniList] = id };

        if (listed.MalId is { } malId)
            ids[MediaIdKeys.MyAnimeList] = malId.ToString(CultureInfo.InvariantCulture);

        return new SiteEntry
        {
            Id = id,
            Title = listed.Entry.Title,
            OtherTitles = [.. new[] { listed.English, listed.Romaji }.OfType<string>().Where(title => title != listed.Entry.Title)],
            Url = new Uri($"https://anilist.co/anime/{id}"),
            Kind = listed.Format == "MOVIE" ? MediaKind.Movie : MediaKind.Episode,
            IsAnime = true,
            Ids = ids,
            PosterUrl = listed.Cover,
            Year = listed.Year,
            Status = StatusOf(listed.Entry.Status),
            Progress = listed.Entry.Progress ?? 0,
            Episodes = listed.Entry.Episodes,
            ChangedAt = listed.ChangedAt
        };
    }

    private static WatchStatus? StatusOf(string? status) => status switch
    {
        "CURRENT" or Rewatching => WatchStatus.Watching,
        "PLANNING" => WatchStatus.Planning,
        "PAUSED" => WatchStatus.Paused,
        "COMPLETED" => WatchStatus.Completed,
        "DROPPED" => WatchStatus.Dropped,
        _ => null
    };

    private static string NameOf(WatchStatus status) => status switch
    {
        WatchStatus.Planning => "PLANNING",
        WatchStatus.Paused => "PAUSED",
        WatchStatus.Completed => "COMPLETED",
        WatchStatus.Dropped => "DROPPED",
        _ => "CURRENT"
    };
}
