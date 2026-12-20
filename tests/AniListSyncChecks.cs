#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.AniListSync/Aura.Presence.AniListSync.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj
#:project ../../AuraPresence/services/Aura.Presence.Services.AniList/Aura.Presence.Services.AniList.csproj

using System.Text.Json;
using Aura.Presence.AniListSync;
using Aura.Presence.Sdk;
using Aura.Presence.Services.AniList;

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
Check(tracker.Claim("stremio", episode with { Position = 23 * minutes, State = PlaybackState.Paused }) is null, "the same episode syncs only once");
Check(tracker.Claim("other", episode) is not null, "another source is its own episode");
Check(tracker.Claim("stremio", episode with { Ids = new Dictionary<string, string> { [MediaIdKeys.AniList] = "154587" } }) is not null,
    "an episode tries again once its ids are known");
Check(tracker.Claim("stremio", episode with { Episode = 5 }) is not null, "the next episode syncs");
tracker.Release(key!);
Check(tracker.Claim("stremio", episode) is not null, "a released episode can sync again");
Check(tracker.Claim("stremio", episode with { Kind = MediaKind.Movie, Episode = null }) is null, "movies never sync");
Check(tracker.Claim("stremio", episode with { Season = 0, Episode = 9 }) is null, "specials never sync");
Check(tracker.Claim("stremio", episode with { Episode = 6, Duration = null }) is null, "no duration, no sync");
Check(new WatchTracker(100).Claim("stremio", episode) is null, "the threshold setting is used");

var seasonOne = new AniListMedia(154587, AniListMediaType.Anime, "Sousou no Frieren", "Frieren: Beyond Journey’s End");
var seasonTwo = new AniListMedia(182255, AniListMediaType.Anime, "Sousou no Frieren 2nd Season", "Frieren: Beyond Journey’s End Season 2");
var spinOff = new AniListMedia(189513, AniListMediaType.Anime, "Sousou no Frieren: ●● no Mahou Part 2", null);

Check(AniListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 1, seasonOne, strict: true), "strict match ignores punctuation and curly quotes");
Check(!AniListSyncPlugin.Accepts("Frieren", 1, seasonOne, strict: true), "strict match needs the whole title");
Check(AniListSyncPlugin.Accepts("Frieren", 1, seasonOne, strict: false), "anime match accepts a contained title");
Check(AniListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 2, seasonTwo, strict: true), "season 2 starts with the base title");
Check(!AniListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 2, seasonOne, strict: true), "season 2 never takes season 1");
Check(!AniListSyncPlugin.Accepts("Frieren: Beyond Journey's End", 2, spinOff, strict: true), "season 2 needs the base title first");
Check(AniListSyncPlugin.Accepts("Frieren", 2, seasonTwo, strict: false), "anime season 2 contains the base title");
Check(AniListSyncPlugin.Accepts("Overlord", 3, new AniListMedia(101474, AniListMediaType.Anime, "Overlord III", "Overlord III"), strict: true), "roman numeral sequels match");
Check(!AniListSyncPlugin.Accepts("Breaking Bad", null, seasonOne, strict: true), "unrelated titles never match");
Check(AniListSyncPlugin.Accepts("Pokemon", null, new AniListMedia(1, AniListMediaType.Anime, "Pokémon", null), strict: true), "accents are ignored");

Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", 12, 3, "CURRENT"), addToList: true) == ("CURRENT", false), "next episode is current");
Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", 12, null, null), addToList: true) == ("CURRENT", false), "first watch adds the entry");
Check(AniListSyncPlugin.StatusFor(12, new AniListEntry(1, "Show", 12, 11, "CURRENT"), addToList: true) == ("COMPLETED", false), "last episode completes");
Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", null, 3, "CURRENT"), addToList: true) == ("CURRENT", false), "airing show without a total");
Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", 12, 1, "REPEATING"), addToList: true) == ("REPEATING", false), "a rewatch stays a rewatch");
Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", 12, 4, "CURRENT"), addToList: true) is null, "already watched is skipped");
Check(AniListSyncPlugin.StatusFor(4, new AniListEntry(1, "Show", 12, 12, "COMPLETED"), addToList: true) is null, "completed is skipped");
Check(AniListSyncPlugin.StatusFor(13, new AniListEntry(1, "Show", 12, 3, "CURRENT"), addToList: true) is null, "an episode past the total is skipped");
Check(AniListSyncPlugin.StatusFor(12, new AniListEntry(1, "Show", 12, 11, "REPEATING"), addToList: true) == ("COMPLETED", true), "finishing a rewatch counts it");
Check(AniListSyncPlugin.StatusFor(1, new AniListEntry(1, "Show", 12, 12, "COMPLETED"), addToList: true, countRewatches: true) == ("REPEATING", false), "episode 1 of a completed show starts a rewatch");
Check(AniListSyncPlugin.StatusFor(1, new AniListEntry(1, "Show", 12, 12, "COMPLETED"), addToList: true) is null, "rewatches off leaves a completed show alone");
Check(AniListSyncPlugin.StatusFor(2, new AniListEntry(1, "Show", 12, 12, "COMPLETED"), addToList: true, countRewatches: true) is null, "only episode 1 starts a rewatch");
Check(AniListSyncPlugin.StatusFor(1, new AniListEntry(1, "Movie", 1, 1, "COMPLETED"), addToList: true, countRewatches: true) == ("COMPLETED", true), "a one-episode rewatch finishes at once");
Check(AniListSyncPlugin.StatusFor(1, new AniListEntry(1, "Show", 12, 7, "CURRENT"), addToList: true, countRewatches: true) is null, "an earlier episode of a show still being watched is no rewatch");

var setup = new Store();
Check(AniListSyncPlugin.SetupStep(setup) == 1, "setup starts with creating a client");
setup.Set(AniListSyncPlugin.ClientIdSetting, "aB3dE5fG7hJ9kL1mN3pQ5rS7tU9vW1xY3zA5bC7d");
Check(AniListSyncPlugin.SetupStep(setup) == 1, "a pasted secret is not a client ID");
Check(AniListSyncPlugin.SignInUrl(setup).AbsolutePath == "/settings/developer", "without a client ID, sign-in opens the developer page");
setup.Set(AniListSyncPlugin.ClientIdSetting, "12345");
Check(AniListSyncPlugin.SetupStep(setup) == 2, "a client ID moves on to sign-in");
Check(AniListSyncPlugin.SignInUrl(setup).Query == "?client_id=12345&response_type=token", "sign-in uses the user's client");
setup.Set(AniListSyncPlugin.TokenSetting, "token");
Check(AniListSyncPlugin.SetupStep(setup) is null, "a token finishes setup");
setup.Set(AniListSyncPlugin.TokenSetting, "");
Check(AniListSyncPlugin.SetupStep(setup) == 2, "signing out goes back to sign-in");

Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, null, null), addToList: true) == ("CURRENT", false), "a show not on the list is added as watching");
Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, 1, "PLANNING"), addToList: true) == ("CURRENT", false), "a planned show moves to watching");
Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, null, null), addToList: false) is null, "adding off leaves a show not on the list alone");
Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, 1, "PLANNING"), addToList: false) is null, "adding off leaves a planned show alone");
Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, 2, "CURRENT"), addToList: false) == ("CURRENT", false), "adding off still updates a watching show");
Check(AniListSyncPlugin.StatusFor(3, new AniListEntry(1, "X", 12, 2, "REPEATING"), addToList: false) == ("REPEATING", false), "adding off still updates a rewatch");

var swordTwo = new AniListMedia(159042, AniListMediaType.Anime, "Tensei Shitara Ken Deshita 2nd Season", "Reincarnated as a Sword Season 2");
Check(AniListSyncPlugin.SearchFor("Reincarnated as a Sword Season 2", 2) == "Reincarnated as a Sword Season 2", "the season isn't added twice");
Check(AniListSyncPlugin.SearchFor("Tensei Shitara Ken Deshita 2nd Season", 2) == "Tensei Shitara Ken Deshita Season 2", "a season written the other way isn't added twice either");
Check(AniListSyncPlugin.SearchFor("Frieren", 2) == "Frieren Season 2" && AniListSyncPlugin.SearchFor("Frieren", 1) == "Frieren", "a missing season is added");
Check(AniListSyncPlugin.Accepts("Reincarnated as a Sword Season 2", 2, swordTwo, strict: false), "a title that names its season matches");
Check(!AniListSyncPlugin.Accepts("Reincarnated as a Sword Season 2", 2, swordTwo with { Romaji = null, English = "Reincarnated as a Sword" }, strict: false), "but never season 1");

const string OnePiece = """{"id":21,"idMal":21,"format":"TV","episodes":null,"seasonYear":1999,"title":{"romaji":"ONE PIECE","english":"One Piece"},"coverImage":{"large":"https://example.com/21.jpg"}}""";
string Media(int id, string format = "TV") => $$$"""{"id":{{{id}}},"idMal":{{{id + 1000}}},"format":"{{{format}}}","episodes":12,"seasonYear":2023,"title":{"romaji":"Show {{{id}}}","english":null},"coverImage":{"large":null}}""";
string Listed(string media, string status, int progress) => $$$"""{"progress":{{{progress}}},"status":"{{{status}}}","updatedAt":1766000000,"media":{{{media}}}}""";
string Chunk(bool more, params string[] lists) => $$$"""{"data":{"MediaListCollection":{"hasNextChunk":{{{(more ? "true" : "false")}}},"lists":[{{{string.Join(',', lists.Select(list => $"{{\"entries\":[{list}]}}"))}}}] } } }""";

var web = new FakeAniList();
var site = new AniListSite(new AniListAccount(new HttpClient(web), "token"), new AniListRepeat(new HttpClient(web), "token"), (_, _) => Task.FromResult<int?>(null), 85);
web.Answers.Enqueue("""{"data":{"Viewer":{"id":7,"name":"zoe"}}}""");
web.Answers.Enqueue(Chunk(true, $"{Listed(Media(1), "CURRENT", 3)},{Listed(Media(2), "PLANNING", 0)}", $"{Listed(Media(1), "CURRENT", 3)},{Listed(Media(3), "PAUSED", 5)}"));
web.Answers.Enqueue(Chunk(false, $"{Listed(Media(4), "DROPPED", 2)},{Listed(Media(5, "MOVIE"), "COMPLETED", 1)},{Listed(OnePiece, "REPEATING", 8)}"));
var list = await site.ReadAsync(CancellationToken.None);
Check(list.Count == 6, "both chunks, each anime once");
Check(list.Select(entry => entry.Status).SequenceEqual([WatchStatus.Watching, WatchStatus.Planning, WatchStatus.Paused, WatchStatus.Dropped, WatchStatus.Completed, WatchStatus.Watching]), "every status is read, a rewatch as Watching");
Check(list[0] is { Progress: 3, Episodes: 12, Year: 2023, IsAnime: true, Kind: MediaKind.Episode } && list[0].Ids[MediaIdKeys.MyAnimeList] == "1001" && list[0].Ids[MediaIdKeys.AniList] == "1", "the MyAnimeList id comes along");
Check(list[4].Kind == MediaKind.Movie && list[5] is { Title: "One Piece", Episodes: null, PosterUrl: "https://example.com/21.jpg", Url.AbsoluteUri: "https://anilist.co/anime/21" }, "titles, posters and links are read");
Check(web.Bodies[1].Contains("\"chunk\":1") && web.Bodies[2].Contains("\"chunk\":2") && web.Bodies[1].Contains("\"userId\":7"), "the chunks are asked for one by one");

web.Answers.Enqueue(Chunk(false, $"{Listed(Media(1), "COMPLETED", 12).Replace("\"media\"", "\"completedAt\":{\"year\":2021,\"month\":5,\"day\":1},\"media\"")},{Listed(Media(2), "COMPLETED", 12).Replace("\"media\"", "\"completedAt\":{\"year\":2021,\"month\":null,\"day\":null},\"media\"")}"));
Check((await site.ReadAsync(CancellationToken.None)).Select(entry => entry.FinishedOn).SequenceEqual([new DateOnly(2021, 5, 1), null]) && web.Bodies[^1].Contains("completedAt"), "a whole finish date is read");

string Activity(int id, string status, string? progress, int at) => $$$"""{"id":{{{id}}},"status":"{{{status}}}","progress":{{{(progress is null ? "null" : $"\"{progress}\"")}}},"createdAt":{{{at}}},"media":{"id":1} }""";
string Feed(bool more, params string[] activities) => $$$"""{"data":{"Page":{"pageInfo":{"hasNextPage":{{{(more ? "true" : "false")}}} },"activities":[{{{string.Join(',', activities)}}}] } } }""";
var pastSite = new AniListSite(new AniListAccount(new HttpClient(web), "token"), new AniListRepeat(new HttpClient(web), "token"), (_, _) => Task.FromResult<int?>(null), 85, TimeSpan.Zero);
web.Bodies.Clear();
web.Answers.Enqueue("""{"data":{"Viewer":{"id":7,"name":"zoe"}}}""");
web.Answers.Enqueue(Feed(true, Activity(9, "completed", null, 1600000900), "{}", Activity(8, "watched episode", "3 - 5", 1600000800)));
web.Answers.Enqueue("""{"errors":[{"message":"Too Many Requests.","status":429}]}""");
web.Answers.Enqueue(Feed(true, Activity(8, "watched episode", "3 - 5", 1600000800), Activity(7, "plans to watch", null, 1600000700), Activity(6, "rewatched episode", "2", 1600000600)));
web.Answers.Enqueue(Feed(false, Activity(5, "dropped", "2", 1600000500), Activity(4, "watched episode", "1", 1600000400)));
var past = await pastSite.PastAsync(null, CancellationToken.None);
Check(past.Select(watch => $"{watch.EntryId}:{watch.Episode?.Number}:{watch.At.ToUnixTimeSeconds() % 1000}").SequenceEqual(["1::900", "1:3:800", "1:4:800", "1:5:800", "1:2:600", "1:1:400"]), "old activity gives each episode its date, once, and waits when AniList asks to");
Check(web.Bodies[2].Contains("\"before\":1600000801") && web.Bodies[^1].Contains("\"before\":1600000601") && web.Bodies[1].Contains("\"after\":0") && web.Bodies[1].Contains("\"userId\":7"), "it goes back page by page");
web.Answers.Enqueue(Feed(true));
Check((await pastSite.PastAsync(DateTimeOffset.FromUnixTimeSeconds(1600000000), CancellationToken.None)).Count == 0 && web.Bodies[^1].Contains("\"after\":1600000000"), "later reads ask only for what is new");

string OnList(string media, string status, int progress) => $$$"""{"data":{"Media":{{{media[..^1]}}},"mediaListEntry":{"progress":{{{progress}}},"status":"{{{status}}}","updatedAt":1766000000} } } }""";
string SavedAs(string status, int progress) => $$$"""{"data":{"SaveMediaListEntry":{"progress":{{{progress}}},"status":"{{{status}}}"} } }""";
web.Answers.Enqueue(OnList(Media(1), "CURRENT", 3));
web.Answers.Enqueue(SavedAs("PAUSED", 3));
var changed = await site.SaveAsync(list[0], new SiteChange(WatchStatus.Paused, null, []), CancellationToken.None);
Check(Variables() is var sent && sent.Contains("\"status\":\"PAUSED\"") && !sent.Contains("progress"), "a status change leaves the progress alone");
Check(changed is { Status: WatchStatus.Paused, Progress: 3, Title: "Show 1" }, "the saved entry comes back");
web.Answers.Enqueue(OnList(OnePiece, "REPEATING", 8));
web.Answers.Enqueue(SavedAs("REPEATING", 9));
await site.SaveAsync(list[5], new SiteChange(WatchStatus.Watching, 9, [new(null, 9)]), CancellationToken.None);
Check(Variables() is var rewatch && rewatch.Contains("\"progress\":9") && !rewatch.Contains("status"), "a rewatch stays a rewatch");
web.Answers.Enqueue(OnList(Media(1), "REPEATING", 11));
web.Answers.Enqueue("""{"data":{"Media":{"mediaListEntry":{"repeat":1}}}}""");
web.Answers.Enqueue("""{"data":{"SaveMediaListEntry":{"repeat":2}}}""");
changed = await site.SaveAsync(list[0], new SiteChange(WatchStatus.Completed, 12, [new(null, 12)]), CancellationToken.None);
Check(Variables().Contains("\"repeat\":2") && changed is { Status: WatchStatus.Completed, Progress: 12 }, "finishing a rewatch counts it");
web.Answers.Enqueue(OnList(Media(1), "CURRENT", 11));
web.Answers.Enqueue(SavedAs("CURRENT", 11));
await site.SaveAsync(list[0], new SiteChange(WatchStatus.Watching, 9, [new(null, 9)]), CancellationToken.None);
Check(!Variables().Contains("progress"), "a change never lowers the progress");
web.Answers.Enqueue("""{"data":{"Page":{"media":[""" + Media(8)[..^1] + ""","mediaListEntry":null}]}}}""");
Check((await site.SearchAsync("show", CancellationToken.None)).Single() is { Id: "8", Status: null, Progress: 0 }, "a search finds shows that aren't on the list");

var context = new FakeContext();
context.Settings.Set(AniListSyncPlugin.TokenSetting, "token");
web = new FakeAniList { Default = """{"data":{"Viewer":{"id":7,"name":"zoe"}}}""" };
var plugin = new AniListSyncPlugin(new HttpClient(web));
await plugin.StartAsync(context, CancellationToken.None);
Check(context.Site is { Name: "AniList", AnimeOnly: true, WatchedPercent: 80 }, "the list is there as soon as syncing starts");
var watched = episode with { Ids = new Dictionary<string, string> { [MediaIdKeys.AniList] = "1" }, Title = "Show 1" };
context.Picked = "42";
web.When["mediaListEntry"] = OnList(Media(42), "CURRENT", 3);
web.When["SaveMediaListEntry"] = SavedAs("CURRENT", 4);
await context.Publish(watched);
Check(await context.Reported() is { Outcome: SyncOutcome.Synced, Entry: { Id: "42", Progress: 4, Status: WatchStatus.Watching } }, "a synced episode is reported with its entry");
Check(web.Bodies.Last(body => body.Contains("SaveMediaListEntry")).Contains("\"mediaId\":42") && !web.Bodies.Any(body => body.Contains("\"search\"")), "a picked match is used without searching");
web.When["mediaListEntry"] = OnList(Media(42), "CURRENT", 9);
await context.Publish(watched with { Episode = 5 });
Check(await context.Reported() is { Outcome: SyncOutcome.AlreadyThere, Entry.Progress: 9 }, "an episode the site already has is reported");
context.Picked = null;
web.When["search"] = """{"data":{"Page":{"media":[]}}}""";
await context.Publish(watched with { Title = "Nobody knows this", Ids = new Dictionary<string, string>() });
Check(await context.Reported() is { Outcome: SyncOutcome.NoMatch, Entry: null }, "a missing match is reported");
web.Offline = true;
await context.Publish(watched with { Episode = 6 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed }, "an unreachable site is reported");
web.Offline = false;
web.Rejects = true;
await context.Publish(watched with { Episode = 7 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed } && context.Site is null, "a rejected sign-in takes the list away");
await plugin.StopAsync(CancellationToken.None);

Console.WriteLine("All AniList sync checks passed.");

string Variables() => JsonDocument.Parse(web.Bodies[^1]).RootElement.GetProperty("variables").GetRawText();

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

sealed class FakeAniList : HttpMessageHandler
{
    public Queue<string> Answers { get; } = new();

    public Dictionary<string, string> When { get; } = [];

    public string? Default { get; init; }

    public bool Offline { get; set; }

    public bool Rejects { get; set; }

    public List<string> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);

        lock (Bodies)
            Bodies.Add(body);

        if (Offline)
            throw new HttpRequestException("offline");

        var answer = Rejects ? """{"errors":[{"message":"Invalid token","status":400}]}"""
            : Answers.TryDequeue(out var next) ? next : When.LastOrDefault(known => body.Contains(known.Key)).Value ?? Default!;

        return new HttpResponseMessage { Content = new StringContent(answer) };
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
