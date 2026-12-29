using Aura.Presence.Sdk;

namespace Aura.Presence.SerienStream;

public sealed class SerienStreamPlugin : IPresencePlugin
{
    public const string IconUrl = "https://raw.githubusercontent.com/Nyakaze/AuraPlugins/main/plugins/Aura.Presence.SerienStream/icon.png";

    public static readonly string[] KnownHosts = ["serienstream.to", "serienstream.cx", "s.to", "186.2.175.5"];

    private const string DomainsUrl = "https://serien.domains/";
    private const int MissingPollsBeforeClear = 3;
    private const int FetchAttempts = 3;
    private const string HideWhenPausedSetting = "hideWhenPaused";
    private const string PausedOnlySetting = "pausedOnly";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RepublishInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AllowedDrift = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PausedHideDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HostsLifetime = TimeSpan.FromHours(12);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private string[] _hosts = KnownHosts;
    private DateTimeOffset _hostsReadAt;
    private string? _episodeKey;
    private string? _showName;
    private string? _episodeTitle;
    private int _episodeFetches;
    private string? _imdbSlug;
    private string? _imdbId;
    private int _imdbFetches;
    private int _missingPolls;
    private bool _hideWhenPaused;
    private bool _pausedOnly;
    private DateTimeOffset? _pausedSince;
    private string? _shownKey;
    private DateTimeOffset? _shownStart;
    private DateTimeOffset _publishedAt;

    public string Id => "serienstream";

    public string DisplayName => "SerienStream";

    public int DefaultPriority => 100;

    public string Description => "Shows what you watch on SerienStream (s.to) in your browser, read through the Aura browser extension.";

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
        _http.Dispose();
        _lifetime?.Dispose();
    }

    public static BrowserPage? Pick(IEnumerable<BrowserPage> pages) =>
        pages.Where(page => page.Video is not null && SerienStreamPage.Episode(page.Url) is not null)
            .OrderBy(page => page.Video!.Paused)
            .ThenByDescending(page => page.Active)
            .FirstOrDefault();

    public static NowPlaying ToNowPlaying(string show, int season, int episode, string? episodeTitle, string? imdbId, BrowserVideo video) => new()
    {
        Title = show,
        Kind = MediaKind.Episode,
        Season = season,
        Episode = episode,
        EpisodeTitle = episodeTitle,
        PosterUrl = imdbId is null ? null : $"https://images.metahub.space/poster/medium/{imdbId}/img",
        Ids = imdbId is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [MediaIdKeys.Imdb] = imdbId },
        State = video.Paused ? PlaybackState.Paused : PlaybackState.Playing,
        Position = video.Position,
        Duration = video.Duration
    };

    public static string StateLine(NowPlaying media, bool pausedOnly = false)
    {
        var label = $"S{media.Season:00}E{media.Episode:00}";

        if (media.State is not PlaybackState.Paused)
            return label;

        return pausedOnly ? "Paused" : $"{label} - Paused";
    }

    public static bool HidesActivity(bool hideWhenPaused, DateTimeOffset? pausedSince, DateTimeOffset now) =>
        hideWhenPaused && now - pausedSince >= PausedHideDelay;

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await PollAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _context.Log.Warn("Reading SerienStream failed.", exception);
                _context.ReportHealth(PluginHealth.Degraded, "Couldn't read SerienStream; check the log.");
            }

            try
            {
                await Task.Delay(PollInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        if (DateTimeOffset.UtcNow - _hostsReadAt >= HostsLifetime)
        {
            _hostsReadAt = DateTimeOffset.UtcNow;
            _ = ReadHostsAsync(token);
        }

        var browser = _context.Browser;

        if (Pick(_hosts.SelectMany(browser.PagesOn).ToList()) is not { Video: { } video } page)
        {
            _context.ReportHealth(PluginHealth.Waiting,
                browser.IsConnected ? "Nothing is playing on SerienStream." : "Waiting for the Aura browser extension.");

            if (++_missingPolls >= MissingPollsBeforeClear)
                await ClearAsync();

            return;
        }

        _missingPolls = 0;
        var (slug, season, episode) = SerienStreamPage.Episode(page.Url)!.Value;
        var key = $"{slug}/{season}/{episode}";

        if (key != _episodeKey)
        {
            _episodeKey = key;
            _showName = null;
            _episodeTitle = null;
            _episodeFetches = 0;
        }

        if (slug != _imdbSlug)
        {
            _imdbSlug = slug;
            _imdbId = null;
            _imdbFetches = 0;
        }

        if (_showName is null && _episodeFetches < FetchAttempts)
            await ReadEpisodeAsync(browser, page, season, episode, token);

        if (_imdbId is null && _imdbFetches < FetchAttempts)
            await ReadImdbAsync(browser, page, slug, token);

        _context.ReportHealth(_showName is null ? PluginHealth.Degraded : PluginHealth.Healthy,
            _showName is null ? "Couldn't read the episode page; check the log." : "Reading SerienStream through the Aura browser extension.");
        await ShowAsync(ToNowPlaying(_showName ?? SerienStreamPage.NameFromSlug(slug), season, episode, _episodeTitle, _imdbId, video));
    }

    private async Task ReadEpisodeAsync(IBrowser browser, BrowserPage page, int season, int episode, CancellationToken token)
    {
        _episodeFetches++;
        var html = await browser.FetchAsync(page, page.Url.AbsolutePath, token);
        _showName = SerienStreamPage.ShowName(html);
        _episodeTitle = SerienStreamPage.EpisodeTitle(html, season, episode);

        if (_showName is null)
            _context.Log.Warn($"The page {page.Url.AbsolutePath} was {(html is null ? "not readable" : "in an unknown format")} (attempt {_episodeFetches}).");
        else
            _context.Log.Info($"Now playing '{_showName}' S{season}E{episode} '{_episodeTitle}'.");
    }

    private async Task ReadImdbAsync(IBrowser browser, BrowserPage page, string slug, CancellationToken token)
    {
        _imdbFetches++;
        var html = await browser.FetchAsync(page, $"/serie/{slug}", token);
        _imdbId = SerienStreamPage.ImdbId(html);

        if (_imdbId is not null)
            _context.Log.Info($"'{slug}' is {_imdbId} on IMDb.");
        else if (_imdbFetches == FetchAttempts)
            _context.Log.Warn($"No IMDb link on /serie/{slug}; showing it without a poster or tracker ids.");
    }

    private async Task ReadHostsAsync(CancellationToken token)
    {
        try
        {
            var page = await _http.GetStringAsync(DomainsUrl, token);

            if (SerienStreamPage.ScriptPath(page) is not { } path)
            {
                _context.Log.Warn("serien.domains changed its layout; reading only the built-in SerienStream addresses.");
                return;
            }

            var listed = SerienStreamPage.Hosts(await _http.GetStringAsync(new Uri(new Uri(DomainsUrl), path), token));
            _hosts = [.. KnownHosts.Union(listed)];
            _context.Log.Info($"serien.domains lists {string.Join(", ", listed)}; reading {string.Join(", ", _hosts)}.");
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            _context.Log.Warn("Reading SerienStream's addresses from serien.domains failed; reading only the built-in ones.", exception);
        }
    }

    private async Task ShowAsync(NowPlaying media)
    {
        var now = DateTimeOffset.UtcNow;
        var startedAt = now - media.Position;
        var activity = new PresenceActivity
        {
            Kind = ActivityKind.Watching,
            Name = media.Title,
            Details = media.Title,
            State = StateLine(media, _pausedOnly),
            LargeImage = new PresenceImage(media.PosterUrl ?? IconUrl, media.EpisodeTitle ?? media.Title),
            StartedAt = startedAt,
            EndsAt = startedAt + media.Duration
        };
        var key = $"{activity.Name}\n{activity.State}\n{activity.LargeImage.Key}\n{activity.LargeImage.Text}\n{activity.EndsAt is null}";
        var allowedDrift = media.State is PlaybackState.Paused ? RepublishInterval : AllowedDrift;
        _pausedSince = media.State is PlaybackState.Paused ? _pausedSince ?? now : null;
        var hidden = HidesActivity(_hideWhenPaused, _pausedSince, now);
        var unchanged = hidden
            ? _shownKey is null
            : key == _shownKey && (startedAt - _shownStart)?.Duration() < allowedDrift;

        if (!unchanged && hidden)
        {
            _shownKey = null;
            await _context.Activity.ClearAsync();
            _context.Log.Info("Paused for 5 minutes; hiding the activity until playback resumes.");
        }
        else if (!unchanged)
        {
            await _context.Activity.ReportAsync(activity);
            _shownKey = key;
            _shownStart = startedAt;
        }

        if (!unchanged || now - _publishedAt >= RepublishInterval)
        {
            await _context.Media.PublishAsync(media);
            _publishedAt = now;
        }
    }

    private async Task ClearAsync()
    {
        _episodeKey = null;
        _showName = null;
        _episodeTitle = null;
        _episodeFetches = 0;
        _missingPolls = 0;
        _pausedSince = null;

        if (_shownKey is null && _publishedAt == default)
            return;

        _shownKey = null;
        _shownStart = null;
        _publishedAt = default;
        await _context.Activity.ClearAsync();
        await _context.Media.PublishAsync(null);
    }
}
