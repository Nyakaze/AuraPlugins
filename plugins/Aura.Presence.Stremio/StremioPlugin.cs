using Aura.Presence.Sdk;
using Aura.Presence.Services.AniList;
using Aura.Presence.Services.Cinemeta;

namespace Aura.Presence.Stremio;

public sealed partial class StremioPlugin : IPresencePlugin
{
    public const string IconUrl = "https://raw.githubusercontent.com/Nyakaze/AuraPlugins/main/plugins/Aura.Presence.Stremio/icon.png";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RepublishInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AllowedDrift = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PausedHideDelay = TimeSpan.FromMinutes(5);
    private const int MissingPollsBeforeClear = 4;
    private const string UnknownTitle = "Stremio";
    private const string HideWhenPausedSetting = "hideWhenPaused";
    private const string PausedOnlySetting = "pausedOnly";

    private readonly StremioMediaSession _session = new();
    private readonly StremioLibrary _library = new();
    private readonly AniListClient _aniList = new();
    private readonly CinemetaClient _cinemeta = new();

    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private bool _hideWhenPaused;
    private bool _pausedOnly;
    private DateTimeOffset? _pausedSince;

    private string? _title;
    private PlayerTitle? _player;
    private ReleaseName? _release;
    private LibraryEntry? _entry;
    private int _missingPolls;
    private ShownState? _shown;
    private DateTimeOffset _publishedAt;
    private string? _lookupKey;
    private volatile LookupResult? _lookup;

    public string Id => "stremio";

    public string DisplayName => "Stremio";

    public int DefaultPriority => 100;

    public string Description => "Reads what Stremio plays from Windows media controls and its saved library. Nothing to set up.";

    public IReadOnlyList<PluginSetting> Settings =>
    [
        new ToggleSetting(HideWhenPausedSetting, "Hide when paused", false,
            "Hides your Discord activity after 5 minutes paused. It comes back when you press play."),
        new ToggleSetting(PausedOnlySetting, "Show only \"Paused\" while paused", true,
            "Shows \"Paused\" instead of \"S01E02 - Paused\". The episode comes back when you press play.")
    ];

    public Task StartAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        _context = context;
        _hideWhenPaused = context.Settings.Get(HideWhenPausedSetting, false);
        _pausedOnly = context.Settings.Get(PausedOnlySetting, true);
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => RunAsync(_lifetime.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_lifetime is not null)
            await _lifetime.CancelAsync();

        if (_loop is not null)
            await _loop.WaitAsync(cancellationToken);

        await ClearAsync();
        _aniList.Dispose();
        _cinemeta.Dispose();
        _lifetime?.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollAsync();
            }
            catch (Exception exception)
            {
                _context.Log.Warn("Reading Stremio's playback failed.", exception);
                _context.ReportHealth(PluginHealth.Degraded, "Couldn't read Stremio's playback; check the log.");
            }

            try
            {
                await Task.Delay(PollInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollAsync()
    {
        var playback = await _session.ReadAsync();

        if (playback is null)
        {
            if (++_missingPolls >= MissingPollsBeforeClear)
            {
                _context.ReportHealth(PluginHealth.Waiting, "Nothing is playing in Stremio.");
                await ClearAsync();
            }

            return;
        }

        _missingPolls = 0;

        if (playback.Title != _title)
        {
            _title = playback.Title;
            _player = PlayerTitle.Parse(playback.Title);
            _release = ReleaseOf(playback.Title);
            _entry = null;
            _context.Log.Info($"Now playing '{playback.Title}', read as '{_release.Title}' S{_release.Season}E{_release.Episode}.");
            StartLookup(_release);
        }

        _context.ReportHealth(PluginHealth.Healthy, "Reading Stremio through Windows media controls.");

        if (_entry is null)
            MatchLibraryEntry();

        await ShowAsync(ToNowPlaying(playback));
    }

    public static ReleaseName ReleaseOf(string title) =>
        PlayerTitle.Parse(title) is { } player
            ? new ReleaseName(player.Show, player.Season, player.Episode, false)
            : ReleaseName.Parse(title);

    private void MatchLibraryEntry()
    {
        LibraryEntry? latest;

        try
        {
            latest = _library.ReadLatest();
        }
        catch (Exception exception)
        {
            _context.Log.Warn("Reading Stremio's saved library failed; showing the file name instead.", exception);

            return;
        }

        if (latest is null || !StremioLibrary.Matches(latest, _release!, _lookup?.Title))
            return;

        _entry = latest;
        _context.Log.Info($"Matched '{_title}' to {latest.Name} ({latest.VideoId}).");
    }

    private NowPlaying ToNowPlaying(StremioPlayback playback)
    {
        var release = _release!;
        var lookup = _lookup;
        var player = _player;
        var id = _entry?.Id;
        var episode = player?.Episode ?? id?.Episode ?? release.Episode;
        var kind = player is not null ? MediaKind.Episode
            : _entry?.Type == "movie" ? MediaKind.Movie
            : episode is not null ? MediaKind.Episode
            : _entry is not null || lookup is { IsSeries: false } ? MediaKind.Movie
            : MediaKind.Other;

        return new NowPlaying
        {
            Title = KnownTitle(_entry?.Name, id?.Ids, lookup?.Title, lookup?.Ids) ?? (release.HasTitle ? release.Title : UnknownTitle),
            Kind = kind,
            Season = kind is MediaKind.Episode ? player?.Season ?? id?.Season ?? release.Season : null,
            Episode = kind is MediaKind.Episode ? episode : null,
            EpisodeTitle = player?.EpisodeName,
            Year = lookup?.Year,
            PosterUrl = _entry?.PosterUrl ?? lookup?.PosterUrl,
            Ids = MergeIds(id?.Ids, lookup?.Ids),
            State = playback.State,
            Position = playback.Position,
            Duration = playback.Duration
        };
    }

    private bool LooksLikeAnime(NowPlaying media) => media.IsAnime || _release?.FansubStyle == true;

    private async Task ShowAsync(NowPlaying media)
    {
        var now = DateTimeOffset.UtcNow;
        var startedAt = media.State is PlaybackState.Playing or PlaybackState.Paused && media.Position is { } position
            ? now - position
            : (DateTimeOffset?)null;
        var allowedDrift = media.State is PlaybackState.Paused ? RepublishInterval : AllowedDrift;
        var activity = BuildActivity(media, startedAt);
        _pausedSince = media.State is PlaybackState.Paused ? _pausedSince ?? now : null;
        var hidden = HidesActivity(_hideWhenPaused, _pausedSince, now);

        var unchanged = hidden
            ? _shown is null
            : _shown is { } shown && shown.Details == activity.Details && shown.State == activity.State &&
              shown.Image == activity.LargeImage && shown.ButtonUrl == activity.Buttons[0].Url &&
              shown.EndsAt is null == activity.EndsAt is null &&
              (startedAt is null) == (shown.StartedAt is null) &&
              (startedAt is null || (startedAt.Value - shown.StartedAt!.Value).Duration() < allowedDrift);

        if (!unchanged && hidden)
        {
            _shown = null;
            await _context.Activity.ClearAsync();
            _context.Log.Info("Paused for 5 minutes; hiding the activity until playback resumes.");
        }
        else if (!unchanged)
        {
            await _context.Activity.ReportAsync(activity);
            _shown = new ShownState(activity.Details, activity.State, activity.LargeImage, activity.Buttons[0].Url,
                startedAt, activity.EndsAt);
        }

        if (!unchanged || now - _publishedAt >= RepublishInterval)
        {
            await _context.Media.PublishAsync(media);
            _publishedAt = now;
        }
    }

    public static bool HidesActivity(bool hideWhenPaused, DateTimeOffset? pausedSince, DateTimeOffset now) =>
        hideWhenPaused && now - pausedSince >= PausedHideDelay;

    public static IReadOnlyDictionary<string, string> MergeIds(IReadOnlyDictionary<string, string>? entry,
        IReadOnlyDictionary<string, string>? lookup)
    {
        if (entry is null || lookup is null)
            return entry ?? lookup ?? new Dictionary<string, string>();

        if (!SameShow(entry, lookup))
            return entry;

        var merged = new Dictionary<string, string>(lookup);

        foreach (var (key, value) in entry)
            merged[key] = value;

        return merged;
    }

    public static string? KnownTitle(string? entryName, IReadOnlyDictionary<string, string>? entryIds, string? lookupTitle,
        IReadOnlyDictionary<string, string>? lookupIds) =>
        lookupTitle is not null && (entryName is null || SameShow(entryIds, lookupIds)) ? lookupTitle : entryName;

    private static bool SameShow(IReadOnlyDictionary<string, string>? entry, IReadOnlyDictionary<string, string>? lookup) =>
        entry is not null && lookup is not null &&
        entry.TryGetValue(MediaIdKeys.Imdb, out var imdb) && lookup.TryGetValue(MediaIdKeys.Imdb, out var lookedUp) && imdb == lookedUp;

    public static string? StateLine(NowPlaying media, bool pausedOnly = false)
    {
        var label = pausedOnly && media.State is PlaybackState.Paused ? null : media.Kind switch
        {
            MediaKind.Episode when media.Season is null => $"Episode {media.Episode}",
            MediaKind.Episode => $"S{media.Season:00}E{media.Episode ?? 1:00}",
            MediaKind.Movie when media.Year is { } year => $"Movie ({year})",
            MediaKind.Movie => "Movie",
            _ => null
        };

        var state = media.State switch
        {
            PlaybackState.Paused => "Paused",
            PlaybackState.Loading => "Loading…",
            _ => null
        };

        return label is null ? state : state is null ? label : $"{label} - {state}";
    }

    private PresenceActivity BuildActivity(NowPlaying media, DateTimeOffset? startedAt)
    {
        return new PresenceActivity
        {
            Kind = ActivityKind.Watching,
            Name = media.Title,
            Details = media.Title,
            State = StateLine(media, _pausedOnly),
            LargeImage = new PresenceImage(media.PosterUrl ?? IconUrl, media.EpisodeTitle ?? media.Title),
            StartedAt = startedAt,
            EndsAt = startedAt is { } start && media.Duration is { } duration ? start + duration : null,
            Buttons = [ButtonFor(media)]
        };
    }

    private PresenceButton ButtonFor(NowPlaying media)
    {
        if (_lookup?.AniListUrl is { } aniListUrl)
            return new PresenceButton("View on AniList", aniListUrl);

        if (LooksLikeAnime(media))
            return new PresenceButton("View on AniList", AniListClient.SearchUrl(media.Title));

        return media.Ids.TryGetValue(MediaIdKeys.Imdb, out var imdb)
            ? new PresenceButton("View on SIMKL", new Uri($"https://api.simkl.com/redirect?to=Simkl&imdb={imdb}"))
            : new PresenceButton("View on SIMKL",
                new Uri($"https://simkl.com/search/?q={Uri.EscapeDataString(media.Title)}"));
    }

    private void StartLookup(ReleaseName release)
    {
        var key = $"{release.Title}|{release.Season}|{release.Episode is null}|{release.FansubStyle}";

        if (key == _lookupKey)
            return;

        _lookupKey = key;
        _lookup = null;

        if (!release.HasTitle)
            return;

        var token = _lifetime?.Token ?? CancellationToken.None;

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await FromAniListAsync(release, token) ?? await FromCinemetaAsync(release, token);

                if (key != _lookupKey)
                    return;

                _lookup = result;
                _context.Log.Info(result is null
                    ? $"No online match for '{release.Title}'."
                    : $"Looked up '{release.Title}' as {result.Title} ({string.Join(", ", result.Ids.Select(pair => $"{pair.Key} {pair.Value}"))}).");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _context.Log.Warn($"Looking up '{release.Title}' failed.", exception);
            }
        }, token);
    }

    private async Task<LookupResult?> FromAniListAsync(ReleaseName release, CancellationToken token)
    {
        AniListMedia? found = null;

        foreach (var name in AniListNames(release.Title))
            found ??= await FindOnAniListAsync(release with { Title = name }, token);

        if (found is null)
            return null;

        var ids = new Dictionary<string, string> { [MediaIdKeys.AniList] = found.Id.ToString() };
        var imdbMatch = await _cinemeta.FindAsync(SeasonSuffix().Replace(found.DisplayTitle, string.Empty),
            found.IsMovie ? CinemetaType.Movie : CinemetaType.Series, token);

        if (imdbMatch is not null)
            ids[MediaIdKeys.Imdb] = imdbMatch.ImdbId;

        return new LookupResult(found.DisplayTitle, found.CoverImageUrl, ids, !found.IsMovie, found.Url,
            YearOf(imdbMatch?.ReleaseInfo));
    }

    private async Task<LookupResult?> FromCinemetaAsync(ReleaseName release, CancellationToken token)
    {
        var item = release.Episode is not null
            ? await _cinemeta.FindAsync(release.Title, CinemetaType.Series, token)
            : await _cinemeta.FindAsync(release.Title, CinemetaType.Movie, token) ??
              await _cinemeta.FindAsync(release.Title, CinemetaType.Series, token);

        return item is null
            ? null
            : new LookupResult(item.Name, item.PosterUrl,
                new Dictionary<string, string> { [MediaIdKeys.Imdb] = item.ImdbId }, item.Type is CinemetaType.Series, null,
                YearOf(item.ReleaseInfo));
    }

    private Task<AniListMedia?> FindOnAniListAsync(ReleaseName release, CancellationToken token) =>
        _aniList.FindAnimeAsync(release.Season is > 1 ? $"{release.Title} Season {release.Season}" : release.Title,
            candidate => AniListAccepts(release, candidate), token);

    public static IEnumerable<string> AniListNames(string title) =>
        title.IndexOf(':') is > 0 and var colon ? [title, title[..colon].Trim()] : [title];

    public static bool AniListAccepts(ReleaseName release, AniListMedia candidate) =>
        NameFits(release, candidate.English) || NameFits(release, candidate.Romaji);

    private static bool NameFits(ReleaseName release, string? candidate)
    {
        var wanted = ReleaseName.Normalize(release.Title);
        var found = ReleaseName.Normalize(candidate);

        if (wanted.Length == 0 || found.Length == 0)
            return false;

        if (release.Season is > 1)
            return found != wanted && (release.FansubStyle
                ? found.Contains(wanted, StringComparison.Ordinal)
                : found.StartsWith(wanted, StringComparison.Ordinal));

        return release.FansubStyle
            ? found.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(found, StringComparison.Ordinal)
            : found == wanted;
    }

    private static int? YearOf(string? releaseInfo) =>
        releaseInfo is { Length: >= 4 } && int.TryParse(releaseInfo.AsSpan(0, 4), out var year) ? year : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+(?:Season\s+\d+|\d+(?:st|nd|rd|th)\s+Season)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex SeasonSuffix();

    private async Task ClearAsync()
    {
        _title = null;
        _player = null;
        _release = null;
        _entry = null;
        _missingPolls = 0;
        _lookupKey = null;
        _lookup = null;
        _pausedSince = null;

        if (_shown is null && _publishedAt == default)
            return;

        _shown = null;
        _publishedAt = default;
        await _context.Activity.ClearAsync();
        await _context.Media.PublishAsync(null);
    }

    private sealed record LookupResult(
        string Title,
        string? PosterUrl,
        IReadOnlyDictionary<string, string> Ids,
        bool IsSeries,
        Uri? AniListUrl,
        int? Year);

    private sealed record ShownState(
        string? Details,
        string? State,
        PresenceImage? Image,
        Uri ButtonUrl,
        DateTimeOffset? StartedAt,
        DateTimeOffset? EndsAt);
}
