#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.MyAnimeListSync/Aura.Presence.MyAnimeListSync.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using System.Net;
using System.Text.Json;
using Aura.Presence.MyAnimeListSync;
using Aura.Presence.Sdk;

var minutes = TimeSpan.FromMinutes(1);
var episode = new NowPlaying
{
    Title = "Frieren: Beyond Journey's End",
    Kind = MediaKind.Episode,
    Season = 1,
    Episode = 4,
    Position = 20 * minutes,
    Duration = 24 * minutes
};

var tracker = new WatchTracker(80);
Check(tracker.Claim("stremio", episode with { Position = 18 * minutes }) is null, "below the threshold does not sync");
var key = tracker.Claim("stremio", episode);
Check(key is not null, "at the threshold it syncs");
Check(tracker.Claim("stremio", episode) is null, "the same episode syncs only once");
tracker.Release(key!);
Check(tracker.Claim("stremio", episode) is not null, "a released episode can sync again");
Check(tracker.Claim("stremio", episode with { Season = 0, Episode = 9 }) is null, "specials never sync");

var parsed = MyAnimeListAccount.ToAnime(JsonDocument.Parse("""
    {"id":52991,"title":"Sousou no Frieren","alternative_titles":{"synonyms":[],"en":"Frieren: Beyond Journey’s End","ja":"葬送のフリーレン"},
     "num_episodes":28,"my_list_status":{"status":"completed","score":9,"num_episodes_watched":3,"is_rewatching":true,"num_times_rewatched":2}}
    """).RootElement);
Check(parsed == new MalAnime(52991, "Sousou no Frieren", "Frieren: Beyond Journey’s End", 28, 3, "completed", true, 2), "reads an anime with its list status");
var airing = MyAnimeListAccount.ToAnime(JsonDocument.Parse("""{"id":1,"title":"Show","alternative_titles":{"en":""},"num_episodes":0}""").RootElement);
Check(airing == new MalAnime(1, "Show", null), "no total, no English title and no list entry read as unknown");

var seasonOne = new MalAnime(52991, "Sousou no Frieren", "Frieren: Beyond Journey’s End");
var seasonTwo = new MalAnime(59978, "Sousou no Frieren 2nd Season", "Frieren: Beyond Journey’s End Season 2");
Check(MyAnimeListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 1, seasonOne, strict: true), "strict match ignores punctuation and curly quotes");
Check(MyAnimeListSyncPlugin.Accepts("Sousou no Frieren", 1, seasonOne, strict: true), "the main title matches too");
Check(!MyAnimeListSyncPlugin.Accepts("Frieren", 1, seasonOne, strict: true), "strict match needs the whole title");
Check(MyAnimeListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 2, seasonTwo, strict: true), "season 2 starts with the base title");
Check(!MyAnimeListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 2, seasonOne, strict: true), "season 2 never takes season 1");

Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12, 3, "watching"), addToList: true) == ("watching", false, null), "next episode is watching");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12), addToList: true) == ("watching", false, null), "first watch adds the entry");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12, 0, "plan_to_watch"), addToList: true) == ("watching", false, null), "planned becomes watching");
Check(MyAnimeListSyncPlugin.StatusFor(12, new MalAnime(1, "Show", null, 12, 11, "watching"), addToList: true) == ("completed", false, null), "last episode completes");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, null, 3, "watching"), addToList: true) == ("watching", false, null), "airing show without a total");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12, 1, "completed", true), addToList: true) == ("completed", true, null), "a rewatch stays a rewatch");
Check(MyAnimeListSyncPlugin.StatusFor(12, new MalAnime(1, "Show", null, 12, 11, "completed", true, 2), addToList: true) == ("completed", false, 3), "finishing a rewatch ends it and counts it");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12, 4, "watching"), addToList: true) is null, "already watched is skipped");
Check(MyAnimeListSyncPlugin.StatusFor(4, new MalAnime(1, "Show", null, 12, 12, "completed"), addToList: true) is null, "completed is skipped");
Check(MyAnimeListSyncPlugin.StatusFor(13, new MalAnime(1, "Show", null, 12, 3, "watching"), addToList: true) is null, "an episode past the total is skipped");
Check(MyAnimeListSyncPlugin.StatusFor(1, new MalAnime(1, "Show", null, 12, 12, "completed"), addToList: true, countRewatches: true) == ("completed", true, null), "episode 1 of a completed show starts a rewatch");
Check(MyAnimeListSyncPlugin.StatusFor(1, new MalAnime(1, "Show", null, 12, 12, "completed"), addToList: true) is null, "rewatches off leaves a completed show alone");
Check(MyAnimeListSyncPlugin.StatusFor(2, new MalAnime(1, "Show", null, 12, 12, "completed"), addToList: true, countRewatches: true) is null, "only episode 1 starts a rewatch");
Check(MyAnimeListSyncPlugin.StatusFor(1, new MalAnime(1, "Movie", null, 1, 1, "completed"), addToList: true, countRewatches: true) == ("completed", false, 1), "a one-episode rewatch finishes at once");
Check(MyAnimeListSyncPlugin.StatusFor(1, new MalAnime(1, "Show", null, 12, 7, "watching"), addToList: true, countRewatches: true) is null, "an earlier episode of a show still being watched is no rewatch");

var setup = new Store();
Check(MyAnimeListSyncPlugin.SetupStep(setup) == 1, "setup starts with creating a client");
setup.Set(MyAnimeListSyncPlugin.ClientIdSetting, new string('a', 64));
Check(MyAnimeListSyncPlugin.SetupStep(setup) == 1, "a pasted secret is not a client ID");
Check(MyAnimeListSyncPlugin.SignInUrl(setup).AbsolutePath == "/apiconfig", "without a client ID, sign-in opens the client page");
setup.Set(MyAnimeListSyncPlugin.ClientIdSetting, "0123456789abcdef0123456789abcdef");
setup.Set(MyAnimeListSyncPlugin.VerifierSetting, "verifier");
Check(MyAnimeListSyncPlugin.SetupStep(setup) == 2, "a client ID moves on to sign-in");
Check(MyAnimeListSyncPlugin.SignInUrl(setup).ToString() ==
      "https://myanimelist.net/v1/oauth2/authorize?response_type=code&client_id=0123456789abcdef0123456789abcdef&code_challenge=verifier&code_challenge_method=plain",
    "sign-in uses the user's client and the plain challenge");
setup.Set(MyAnimeListSyncPlugin.TokenSetting, "token");
Check(MyAnimeListSyncPlugin.SetupStep(setup) is null, "a token finishes setup");
setup.Set(MyAnimeListSyncPlugin.TokenSetting, "");
Check(MyAnimeListSyncPlugin.SetupStep(setup) == 2, "signing out goes back to sign-in");

Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12), addToList: true) == ("watching", false, null), "a show not on the list is added as watching");
Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12, 1, "plan_to_watch"), addToList: true) == ("watching", false, null), "a planned show moves to watching");
Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12), addToList: false) is null, "adding off leaves a show not on the list alone");
Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12, 1, "plan_to_watch"), addToList: false) is null, "adding off leaves a planned show alone");
Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12, 2, "watching"), addToList: false) == ("watching", false, null), "adding off still updates a watching show");
Check(MyAnimeListSyncPlugin.StatusFor(3, new MalAnime(1, "X", null, 12, 2, "completed", Rewatching: true), addToList: false) == ("completed", true, null), "adding off still updates a rewatch");

var swordTwo = new MalAnime(53913, "Tensei shitara Ken deshita 2nd Season", "Reincarnated as a Sword Season 2");
Check(MyAnimeListSyncPlugin.SearchFor("Reincarnated as a Sword Season 2", 2) == "Reincarnated as a Sword Season 2", "the season isn't added twice");
Check(MyAnimeListSyncPlugin.SearchFor("Frieren", 2) == "Frieren Season 2" && MyAnimeListSyncPlugin.SearchFor("Frieren", 1) == "Frieren", "a missing season is added");
Check(MyAnimeListSyncPlugin.Accepts("Reincarnated as a Sword Season 2", 2, swordTwo, strict: false), "a title that names its season matches");
Check(!MyAnimeListSyncPlugin.Accepts("Reincarnated as a Sword Season 2", 2, new MalAnime(49891, "Tensei shitara Ken deshita", "Reincarnated as a Sword"), strict: false), "but never season 1");

string Node(int id, string title, string type = "tv", int episodes = 12) => $$$"""{"id":{{{id}}},"title":"{{{title}}}","alternative_titles":{"en":""},"num_episodes":{{{episodes}}},"media_type":"{{{type}}}","main_picture":{"medium":"https://example.com/{{{id}}}.jpg"},"start_season":{"year":2023,"season":"fall"} }""";
string Listed(string node, string status, string count) => $$$"""{"node":{{{node}}},"list_status":{"status":"{{{status}}}",{{{count}}},"updated_at":"2026-12-19T20:00:00+00:00"} }""";
string OnList(string node, string status) => $$$"""{{{node[..^1]}}},"my_list_status":{{{status}}} }""";

var web = new FakeMal();
var site = new MyAnimeListSite(new MyAnimeListAccount(new HttpClient(web), "client", new MalTokens("access", "refresh"), _ => { }), (_, _) => Task.FromResult<int?>(null), 85);
web.When["offset=1000"] = $$$"""{"data":[{{{Listed(Node(3, "Movie", "movie", 1), "plan_to_watch", "\"num_episodes_watched\":0")}}},{{{Listed(Node(4, "Again"), "completed", "\"num_episodes_watched\":2,\"is_rewatching\":true")}}}],"paging":{} }""";
web.When["users/@me/animelist"] = $$$"""{"data":[{{{Listed(Node(1, "Sword"), "watching", "\"num_episodes_watched\":9")}}},{{{Listed(Node(2, "Airing", episodes: 0), "on_hold", "\"num_watched_episodes\":4")}}}],"paging":{"next":"https://api.myanimelist.net/v2/users/@me/animelist?offset=1000"} }""";
var list = await site.ReadAsync(CancellationToken.None);
Check(list.Count == 4 && web.Requests.Count == 2, "reads every page");
Check(web.Requests[0].Contains("limit=1000") && web.Requests[0].Contains("nsfw=true") && web.Requests[0].Contains("list_status"), "asks for the whole list");
Check(list.Select(entry => entry.Progress).SequenceEqual([9, 4, 0, 2]), "reads both names of the episode count");
Check(list.Select(entry => entry.Status).SequenceEqual([WatchStatus.Watching, WatchStatus.Paused, WatchStatus.Planning, WatchStatus.Watching]), "every status is read, a rewatch as Watching");
Check(list[0] is { Id: "1", Title: "Sword", Episodes: 12, Year: 2023, IsAnime: true, PosterUrl: "https://example.com/1.jpg", Url.AbsoluteUri: "https://myanimelist.net/anime/1", ChangedAt: not null } && list[0].Ids[MediaIdKeys.MyAnimeList] == "1", "titles, posters, links and ids are read");
Check(list[1].Episodes is null && list[2].Kind == MediaKind.Movie, "an unknown total and a movie are read");

web.When["users/@me/animelist"] = $$$"""{"data":[{{{Listed(Node(1, "Sword"), "completed", "\"finish_date\":\"2021-03-03\"")}}},{{{Listed(Node(2, "Bow"), "completed", "\"finish_date\":\"2021\"")}}},{{{Listed(Node(3, "Axe"), "dropped", "\"finish_date\":\"2021-03-03\"")}}},{{{Listed(Node(4, "Spear"), "completed", "\"finish_date\":null")}}}],"paging":{} }""";
Check((await site.ReadAsync(CancellationToken.None)).Select(entry => entry.FinishedOn).SequenceEqual([new DateOnly(2021, 3, 3), null, null, null]) && web.Requests[^1].Contains("finish_date"), "a whole finish date of a finished anime is read");

web.When["users/@me/animelist"] = """{"data":[],"paging":{"next":"https://example.com/v2/users/@me/animelist"} }""";
web.Requests.Clear();
var rejected = false;

try
{
    await site.ReadAsync(CancellationToken.None);
}
catch (MalException)
{
    rejected = true;
}

Check(rejected && web.Requests.Count == 1, "a next page on another host is refused");

web.When["GET /v2/anime/1?"] = OnList(Node(1, "Sword"), """{"status":"watching","num_episodes_watched":9}""");
web.When["PATCH /v2/anime/1/"] = """{"status":"on_hold","num_episodes_watched":9,"is_rewatching":false}""";
var changed = await site.SaveAsync(list[0], new SiteChange(WatchStatus.Paused, null, []), CancellationToken.None);
Check(web.Requests[^1].EndsWith(" status=on_hold", StringComparison.Ordinal), "a status change sends only the status");
Check(changed is { Status: WatchStatus.Paused, Progress: 9, Title: "Sword" }, "the saved entry comes back");
web.When["PATCH /v2/anime/1/"] = """{"status":"completed","num_episodes_watched":12}""";
changed = await site.SaveAsync(list[0], new SiteChange(WatchStatus.Completed, null, []), CancellationToken.None);
Check(web.Requests[^1].EndsWith(" status=completed&num_watched_episodes=12", StringComparison.Ordinal) && changed.Progress == 12, "completed counts every episode");
web.When["PATCH /v2/anime/1/"] = """{"status":"watching","num_episodes_watched":9}""";
await site.SaveAsync(list[0], new SiteChange(WatchStatus.Watching, 5, [new(null, 5)]), CancellationToken.None);
Check(web.Requests[^1].EndsWith(" status=watching", StringComparison.Ordinal), "a change never lowers the progress");
web.When["GET /v2/anime/4?"] = OnList(Node(4, "Again"), """{"status":"completed","num_episodes_watched":2,"is_rewatching":true,"num_times_rewatched":1}""");
web.When["PATCH /v2/anime/4/"] = """{"status":"completed","num_episodes_watched":3,"is_rewatching":true}""";
changed = await site.SaveAsync(list[3], new SiteChange(WatchStatus.Watching, 3, [new(null, 3)]), CancellationToken.None);
Check(web.Requests[^1].EndsWith(" num_watched_episodes=3", StringComparison.Ordinal) && changed.Status == WatchStatus.Watching, "a rewatch stays a rewatch");
web.When["PATCH /v2/anime/4/"] = """{"status":"completed","num_episodes_watched":12,"is_rewatching":false}""";
changed = await site.SaveAsync(list[3], new SiteChange(WatchStatus.Completed, 12, [new(null, 12)]), CancellationToken.None);
Check(web.Requests[^1].EndsWith(" status=completed&is_rewatching=false&num_watched_episodes=12&num_times_rewatched=2", StringComparison.Ordinal) && changed.Status == WatchStatus.Completed, "finishing a rewatch counts it");
web.When["GET /v2/anime?q=show"] = $$$"""{"data":[{"node":{{{Node(8, "Show")}}} }]}""";
Check((await site.SearchAsync("show", CancellationToken.None)).Single() is { Id: "8", Status: null, Progress: 0 }, "a search finds shows that aren't on the list");
web.Requests.Clear();
Check((await site.SearchAsync("86", CancellationToken.None)).Count == 0 && web.Requests.Count == 0, "MyAnimeList takes no search under three letters");

var context = new FakeContext();
context.Settings.Set(MyAnimeListSyncPlugin.ClientIdSetting, new string('a', 32));
context.Settings.Set(MyAnimeListSyncPlugin.TokenSetting, "token");
web = new FakeMal { ["users/@me"] = """{"name":"zoe"}""" };
var plugin = new MyAnimeListSyncPlugin(new HttpClient(web));
await plugin.StartAsync(context, CancellationToken.None);
Check(context.Site is { Name: "MyAnimeList", AnimeOnly: true, WatchedPercent: 80 }, "the list is there as soon as syncing starts");
context.Picked = "42";
web.When["GET /v2/anime/42?"] = OnList(Node(42, "Picked"), """{"status":"watching","num_episodes_watched":3}""");
web.When["PATCH /v2/anime/42/"] = """{"status":"watching","num_episodes_watched":4}""";
await context.Publish(episode);
Check(await context.Reported() is { Outcome: SyncOutcome.Synced, Entry: { Id: "42", Progress: 4, Status: WatchStatus.Watching } }, "a synced episode is reported with its entry");
Check(web.Requests.Contains("PATCH /v2/anime/42/my_list_status status=watching&is_rewatching=false&num_watched_episodes=4") && !web.Requests.Any(request => request.Contains("?q=")), "a picked match is used without searching");
web.When["GET /v2/anime/42?"] = OnList(Node(42, "Picked"), """{"status":"watching","num_episodes_watched":9}""");
await context.Publish(episode with { Episode = 5 });
Check(await context.Reported() is { Outcome: SyncOutcome.AlreadyThere, Entry.Progress: 9 }, "an episode the site already has is reported");
context.Picked = null;
web.When["GET /v2/anime?q="] = """{"data":[]}""";
await context.Publish(episode with { Title = "Nobody knows this" });
Check(await context.Reported() is { Outcome: SyncOutcome.NoMatch, Entry: null }, "a missing match is reported");
web.Offline = true;
await context.Publish(episode with { Episode = 6 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed }, "an unreachable site is reported");
web.Offline = false;
web.Rejects = true;
await context.Publish(episode with { Episode = 7 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed } && context.Site is null, "a rejected sign-in takes the list away");
await plugin.StopAsync(CancellationToken.None);

Console.WriteLine("All MyAnimeList sync checks passed.");

static void Check(bool condition, string what)
{
    if (condition)
        return;

    Console.Error.WriteLine($"FAILED: {what}");
    Environment.Exit(1);
}

sealed class Store : IPluginSettings
{
    private readonly Dictionary<string, object?> _values = [];

    public T Get<T>(string key, T defaultValue) => _values.TryGetValue(key, out var value) ? (T)value! : defaultValue;

    public void Set<T>(string key, T value) => _values[key] = value;
}

sealed class FakeMal : HttpMessageHandler
{
    public Dictionary<string, string> When { get; } = [];

    public string this[string part]
    {
        init => When[part] = value;
    }

    public bool Offline { get; set; }

    public bool Rejects { get; set; }

    public List<string> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var line = $"{request.Method} {request.RequestUri!.PathAndQuery}{(request.Content is null ? "" : $" {await request.Content.ReadAsStringAsync(cancellationToken)}")}";

        lock (Requests)
            Requests.Add(line);

        if (Offline)
            throw new HttpRequestException("offline");

        if (Rejects)
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") };

        return new HttpResponseMessage { Content = new StringContent(When.First(known => line.Contains(known.Key)).Value) };
    }
}

sealed class FakeContext : IPluginContext, IMediaBus, IWatchlist, IPluginLog, IDisposable
{
    private readonly System.Collections.Concurrent.BlockingCollection<SyncReport> _reports = [];
    private Func<MediaUpdate, ValueTask>? _handler;

    public IActivityReporter Activity => null!;

    public IMediaBus Media => this;

    public IBrowser Browser => null!;

    public IWatchlist Watchlist => this;

    public IPluginLog Log => this;

    public IPluginSettings Settings { get; } = new Store();

    public string DataDirectory => "";

    public IWatchSite? Site { get; private set; }

    public string? Picked { get; set; }

    public void ReportHealth(PluginHealth health, string? message = null)
    {
    }

    public void Write(PluginLogLevel level, string message, Exception? exception = null)
    {
    }

    public ValueTask PublishAsync(NowPlaying? media) => ValueTask.CompletedTask;

    public IDisposable Subscribe(Func<MediaUpdate, ValueTask> handler)
    {
        _handler = handler;
        return new MemoryStream();
    }

    public IDisposable Register(IWatchSite site)
    {
        Site = site;
        return this;
    }

    public void Dispose() => Site = null;

    public void Report(SyncReport report) => _reports.Add(report);

    public string? PickFor(NowPlaying media) => Picked;

    public ValueTask Publish(NowPlaying media) => _handler!(new MediaUpdate("stremio", media, DateTimeOffset.UtcNow));

    public Task<SyncReport?> Reported() => Task.Run(() => _reports.TryTake(out var report, TimeSpan.FromSeconds(5)) ? report : null);
}
