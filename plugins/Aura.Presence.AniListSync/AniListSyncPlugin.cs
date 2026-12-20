using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aura.Presence.Sdk;
using Aura.Presence.Services.AniList;

namespace Aura.Presence.AniListSync;

public sealed partial class AniListSyncPlugin(HttpClient http) : IPresencePlugin
{
    public const string ClientIdSetting = "clientId";
    public const string TokenSetting = "accessToken";
    public const string ThresholdSetting = "watchedPercent";
    public const int DefaultThreshold = 80;
    public const string AddToListSetting = "addToWatching";
    public const string RewatchSetting = "countRewatches";
    public const string PinRedirect = "https://anilist.co/api/v2/oauth/pin";

    private static readonly Uri DeveloperPage = new("https://anilist.co/settings/developer");

    private readonly HttpClient _http = http;
    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private AniListClient _lookup = null!;
    private AniListAccount _account = null!;
    private AniListRepeat _repeat = null!;
    private WatchTracker _tracker = null!;
    private IDisposable? _subscription;
    private IDisposable? _site;
    private int _threshold;
    private bool _addToList;
    private bool _countRewatches;
    private volatile string? _accountName;
    private string? _watching;

    public AniListSyncPlugin() : this(new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
    {
    }

    public string Id => "anilist-sync";

    public string DisplayName => "AniList Sync";

    public string Description => "Marks the anime episodes you watch as watched on your AniList.";

    public bool ShowsActivity => false;

    public IReadOnlyList<PluginSetting> Settings =>
    [
        new NumberSetting(ThresholdSetting, "Mark as watched at", DefaultThreshold, 50, 100, "%",
                "How much of an episode you watch before it counts.")
            { ShowWhen = settings => SetupStep(settings) is null, Card = "sync" },
        new ToggleSetting(AddToListSetting, "Add to Watching", true,
                "Puts a show on your Watching list as you watch it, also from Planning, Paused or Dropped. Off: only shows already on Watching are updated.")
            { ShowWhen = settings => SetupStep(settings) is null, Card = "sync" },
        new ToggleSetting(RewatchSetting, "Count rewatches", false,
                "Watching episode 1 of a show you've completed starts a rewatch. Its last episode marks it completed again and adds one to your rewatch count.")
            { ShowWhen = settings => SetupStep(settings) is null, Card = "sync" },
        new TextSetting(TokenSetting, _accountName is { } name ? $"Signed in as {name}" : "AniList account", "",
                "Your access token. Click it to see it, or clear it to sign out.", Monospace: true, Secret: true)
            { ShowWhen = settings => SetupStep(settings) is null, Card = "account" },
        new TextSetting(ClientIdSetting, "Client ID", "",
                "The AniList client Aura signs in with. After changing it, clear the token and sign in again.", Monospace: true)
            { ShowWhen = settings => SetupStep(settings) is null, Card = "account" },
        new LinkSetting("Step 1 of 2 · Create an AniList client", _ => DeveloperPage, "Open AniList",
                $"Create a client named Aura with the redirect URL {PinRedirect}. Aura doesn't need its secret.")
            { ShowWhen = settings => SetupStep(settings) is not null },
        new TextSetting(ClientIdSetting, "Client ID", "",
                "The number AniList shows for your new client.", Monospace: true)
            { ShowWhen = settings => SetupStep(settings) is not null },
        new LinkSetting("Step 2 of 2 · Sign in to AniList", SignInUrl, "Sign in",
                "Approve the client on AniList, then paste the token it shows below.")
            { ShowWhen = settings => SetupStep(settings) == 2 },
        new TextSetting(TokenSetting, "Access token", "",
                "The long code AniList shows after you approve.", Monospace: true, Secret: true)
            { ShowWhen = settings => SetupStep(settings) == 2 }
    ];

    public Task StartAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        _context = context;
        var token = context.Settings.Get(TokenSetting, "");

        if (token.Length == 0)
        {
            context.ReportHealth(PluginHealth.Waiting,
                SetupStep(context.Settings) == 2 ? "Step 2 of 2: sign in to AniList and paste the token."
                : context.Settings.Get(ClientIdSetting, "").Length > 0 ? "That client ID isn't a number. Paste the client's ID, not its secret."
                : "Step 1 of 2: create an AniList client and paste its ID.");
            return Task.CompletedTask;
        }

        _threshold = Math.Clamp(context.Settings.Get(ThresholdSetting, DefaultThreshold), 50, 100);
        _addToList = context.Settings.Get(AddToListSetting, true);
        _countRewatches = context.Settings.Get(RewatchSetting, false);
        _lookup = new AniListClient(_http);
        _account = new AniListAccount(_http, token);
        _repeat = new AniListRepeat(_http, token);
        _tracker = new WatchTracker(_threshold);
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var lifetime = _lifetime.Token;
        context.ReportHealth(PluginHealth.Healthy, $"Marks episodes as watched at {_threshold} %.");
        _site = context.Watchlist.Register(new AniListSite(_account, _repeat, ResolveAsync, _threshold));
        _subscription = context.Media.Subscribe(update => OnMediaAsync(update, lifetime));
        _ = Task.Run(() => CheckSignInAsync(lifetime));

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        _site?.Dispose();

        if (_lifetime is not null)
            await _lifetime.CancelAsync();

        _http.Dispose();
        _lifetime?.Dispose();
    }

    public static int? SetupStep(IPluginSettings settings) =>
        settings.Get(TokenSetting, "").Length > 0 ? null : ClientIdOf(settings) is null ? 1 : 2;

    public static Uri SignInUrl(IPluginSettings settings) =>
        ClientIdOf(settings) is { } clientId
            ? new Uri($"https://anilist.co/api/v2/oauth/authorize?client_id={clientId}&response_type=token")
            : DeveloperPage;

    private static string? ClientIdOf(IPluginSettings settings) =>
        settings.Get(ClientIdSetting, "") is { Length: > 0 } clientId && clientId.All(char.IsAsciiDigit) ? clientId : null;

    public static bool Accepts(string title, int? season, AniListMedia candidate, bool strict) =>
        TitleMatches(title, season, candidate.English, strict) || TitleMatches(title, season, candidate.Romaji, strict);

    public static (string Status, bool FinishesRewatch)? StatusFor(int episode, AniListEntry entry, bool addToList, bool countRewatches = false)
    {
        var starting = countRewatches && episode == 1 && entry.Status == "COMPLETED";

        if (!starting && (entry.Progress >= episode || entry.Episodes < episode || !addToList && entry.Status is not ("CURRENT" or "REPEATING")))
            return null;

        var rewatching = starting || entry.Status == "REPEATING";

        return entry.Episodes <= episode ? ("COMPLETED", rewatching) : (rewatching ? "REPEATING" : "CURRENT", false);
    }

    public static string SearchFor(string title, int? season) => season is > 1 ? $"{WithoutSeason(title, season)} Season {season}" : title;

    private static string WithoutSeason(string title, int? season) =>
        SeasonEnding().Match(title) is { Success: true, Index: > 0 } ending && int.Parse(ending.Groups["number"].Value) == season ? title[..ending.Index] : title;

    [GeneratedRegex(@"[\s:,\-–(]*(?:season\s*(?<number>\d{1,2})|(?<number>\d{1,2})(?:st|nd|rd|th)\s+season)\)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEnding();

    private static bool TitleMatches(string title, int? season, string? candidate, bool strict)
    {
        var wanted = Normalize(season is > 1 ? WithoutSeason(title, season) : title);
        var found = Normalize(candidate);

        if (wanted.Length == 0 || found.Length == 0)
            return false;

        if (season is > 1)
            return found != wanted && (strict ? found.StartsWith(wanted, StringComparison.Ordinal) : found.Contains(wanted, StringComparison.Ordinal));

        return strict
            ? found == wanted
            : found.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(found, StringComparison.Ordinal);
    }

    private static string Normalize(string? title) =>
        string.Concat((title ?? "").Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private ValueTask OnMediaAsync(MediaUpdate update, CancellationToken token)
    {
        if (update.Media is { Kind: MediaKind.Episode } seen && $"{update.SourceId}|{seen.Title}|{seen.Season}|{seen.Episode}" is var watching &&
            watching != _watching)
        {
            _watching = watching;
            _context.Log.Info($"Following '{seen.Title}' season {seen.Season?.ToString() ?? "-"} episode {seen.Episode} from {update.SourceId}, " +
                              $"at {seen.Position:h\\:mm\\:ss} of {seen.Duration:h\\:mm\\:ss}; marks it at {_threshold} %.");
        }

        if (update.Media is { } media && _tracker.Claim(update.SourceId, media) is { } key)
            _ = Task.Run(() => SyncAsync(key, media, token));

        return ValueTask.CompletedTask;
    }

    private async Task CheckSignInAsync(CancellationToken token)
    {
        try
        {
            var (_, name) = await _account.ViewerAsync(token);
            _accountName = name;
            _context.Log.Info($"Signed in to AniList as {name}.");
            _context.ReportHealth(PluginHealth.Healthy, $"Signed in as {name}. Marks episodes as watched at {_threshold} %.");
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
        }
        catch (AniListException exception) when (exception.Unauthorized)
        {
            SignInRejected(exception);
        }
        catch (Exception exception)
        {
            _context.Log.Warn("Couldn't check the AniList sign-in.", exception);
        }
    }

    private async Task SyncAsync(string key, NowPlaying media, CancellationToken token)
    {
        var episode = media.Episode!.Value;
        var label = $"'{media.Title}'{(media.Season is { } season ? $" season {season}" : "")} episode {episode}";

        try
        {
            if (await ResolveAsync(media, token) is not { } id)
            {
                _context.Log.Info($"No AniList match for {label}; not syncing it.");
                Report(SyncOutcome.NoMatch);
                return;
            }

            if (await _account.FindAsync(id, token) is not { Entry: var entry } listed)
            {
                _context.Log.Info($"AniList has no anime {id} for {label}; not syncing it.");
                Report(SyncOutcome.NoMatch);
                return;
            }

            if (StatusFor(episode, entry, _addToList, _countRewatches) is not var (status, finishesRewatch))
            {
                _context.Log.Info($"Skipped {label} on {entry.Title} ({id}): {entry.Status ?? "not on your list"}, progress {entry.Progress?.ToString() ?? "none"} of {entry.Episodes?.ToString() ?? "?"}.");
                Report(entry.Progress >= episode ? SyncOutcome.AlreadyThere : SyncOutcome.Skipped, entry.Status is null ? null : listed);
                return;
            }

            if (finishesRewatch)
            {
                var repeat = await _repeat.FinishAsync(id, episode, token);
                _context.Log.Info($"Marked {entry.Title} ({id}) episode {episode} as watched and finished rewatch {repeat}, from {label}.");
            }
            else
            {
                await _account.SaveProgressAsync(id, episode, status, token);
                _context.Log.Info($"Marked {entry.Title} ({id}) episode {episode} as watched, status {status}, from {label}.");
            }

            Report(SyncOutcome.Synced, listed.With(episode, status));
            _context.ReportHealth(PluginHealth.Healthy, $"Marked {entry.Title} episode {episode} as watched.");
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
        }
        catch (AniListException exception) when (exception.Unauthorized)
        {
            SignInRejected(exception);
            Report(SyncOutcome.Failed, message: exception.Message);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or AniListException { Transient: true })
        {
            _tracker.Release(key);
            _context.Log.Warn($"Couldn't reach AniList for {label}; trying again on the next update.", exception);
            Report(SyncOutcome.Failed, message: exception.Message);
            _context.ReportHealth(PluginHealth.Degraded, "Couldn't reach AniList; trying again.");
        }
        catch (Exception exception)
        {
            _context.Log.Error($"Syncing {label} failed.", exception);
            Report(SyncOutcome.Failed, message: exception.Message);
            _context.ReportHealth(PluginHealth.Degraded, "Couldn't sync the last episode; check the log.");
        }

        void Report(SyncOutcome outcome, AniListListed? listed = null, string? message = null) =>
            _context.Watchlist.Report(new SyncReport(media, outcome, listed is null ? null : AniListSite.EntryOf(listed), message));
    }

    private async Task<int?> ResolveAsync(NowPlaying media, CancellationToken token)
    {
        if (int.TryParse(_context.Watchlist.PickFor(media), out var picked))
            return picked;

        if (media.Ids.TryGetValue(MediaIdKeys.AniList, out var aniList) && int.TryParse(aniList, out var aniListId))
            return aniListId;

        if (media.Ids.TryGetValue(MediaIdKeys.MyAnimeList, out var mal) && int.TryParse(mal, out var malId))
            return (await _lookup.FindByMalIdAsync(malId, token))?.Id;

        var strict = !media.IsAnime;

        return (await _lookup.FindAnimeAsync(SearchFor(media.Title, media.Season), candidate => Accepts(media.Title, media.Season, candidate, strict), token))?.Id;
    }

    private void SignInRejected(Exception exception)
    {
        _subscription?.Dispose();
        _site?.Dispose();
        _context.Log.Warn("AniList rejected the access token.", exception);
        _context.ReportHealth(PluginHealth.Failed, "AniList rejected the sign-in; sign in again.");
    }
}

public sealed class WatchTracker(int percent)
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _claimed = new(StringComparer.OrdinalIgnoreCase);

    public string? Claim(string sourceId, NowPlaying media)
    {
        if (media is not { Kind: MediaKind.Episode, Episode: { } episode, Position: { } position, Duration: { } duration } ||
            media.Season is 0 || duration <= TimeSpan.Zero || position / duration * 100 < percent)
            return null;

        var key = $"{sourceId}\n{media.Title}\n{media.Season}\n{episode}\n" +
                  string.Join(',', media.Ids.OrderBy(id => id.Key, StringComparer.Ordinal).Select(id => $"{id.Key}={id.Value}"));

        lock (_gate)
            return _claimed.Add(key) ? key : null;
    }

    public void Release(string key)
    {
        lock (_gate)
            _claimed.Remove(key);
    }
}

public sealed class AniListRepeat(HttpClient http, string token)
{
    private static readonly Uri Endpoint = new("https://graphql.anilist.co");

    private const string RepeatQuery = "query ($id: Int) { Media(id: $id) { mediaListEntry { repeat } } }";

    private const string FinishMutation = """
        mutation ($mediaId: Int, $progress: Int, $repeat: Int) {
          SaveMediaListEntry(mediaId: $mediaId, progress: $progress, status: COMPLETED, repeat: $repeat) { repeat }
        }
        """;

    public async Task<int> FinishAsync(int mediaId, int progress, CancellationToken cancellationToken)
    {
        var entry = (await QueryAsync(RepeatQuery, new JsonObject { ["id"] = mediaId }, cancellationToken)).GetProperty("Media").GetProperty("mediaListEntry");
        var repeat = (entry.ValueKind is JsonValueKind.Object && entry.GetProperty("repeat") is { ValueKind: JsonValueKind.Number } count ? count.GetInt32() : 0) + 1;
        await QueryAsync(FinishMutation, new JsonObject { ["mediaId"] = mediaId, ["progress"] = progress, ["repeat"] = repeat }, cancellationToken);

        return repeat;
    }

    private async Task<JsonElement> QueryAsync(string query, JsonObject variables, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Content = new StringContent(new JsonObject { ["query"] = query, ["variables"] = variables }.ToJsonString(), Encoding.UTF8, "application/json");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await http.SendAsync(request, cancellationToken);
        var status = (int)response.StatusCode;
        JsonElement root;

        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new AniListException($"AniList answered {status} {response.ReasonPhrase}.", status);
        }

        if (root.TryGetProperty("errors", out var errors) && errors is { ValueKind: JsonValueKind.Array } && errors.GetArrayLength() > 0)
            throw new AniListException(errors[0].TryGetProperty("message", out var message) ? message.GetString() ?? "AniList failed." : "AniList failed.",
                errors[0].TryGetProperty("status", out var code) && code.ValueKind is JsonValueKind.Number ? code.GetInt32() : status);

        return root.TryGetProperty("data", out var data) && data.ValueKind is JsonValueKind.Object
            ? data
            : throw new AniListException($"AniList answered {status} {response.ReasonPhrase}.", status);
    }
}
