#:property TargetFramework=net10.0
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:project ../plugins/Aura.Presence.SimklSync/Aura.Presence.SimklSync.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Aura.Presence.Sdk;
using Aura.Presence.SimklSync;

var minutes = TimeSpan.FromMinutes(1);
var episode = new NowPlaying
{
    Title = "Breaking Bad",
    Kind = MediaKind.Episode,
    Season = 2,
    Episode = 4,
    Year = 2008,
    Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt0903747" },
    Position = 40 * minutes,
    Duration = 47 * minutes
};
var movie = new NowPlaying
{
    Title = "Dune: Part Two",
    Kind = MediaKind.Movie,
    Year = 2024,
    Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt15239678" },
    Position = 140 * minutes,
    Duration = 166 * minutes
};

var tracker = new WatchTracker(80);
Check(tracker.Claim("stremio", episode with { Position = 30 * minutes }) is null, "below the threshold does not sync");
var key = tracker.Claim("stremio", episode);
Check(key is not null, "at the threshold it syncs");
Check(tracker.Claim("stremio", episode with { Position = 45 * minutes, State = PlaybackState.Paused }) is null, "the same episode syncs only once");
Check(tracker.Claim("stremio", movie) is not null, "movies sync");
Check(tracker.Claim("stremio", movie with { Position = 150 * minutes }) is null, "the same movie syncs only once");
Check(tracker.Claim("stremio", episode with { Episode = 5 }) is not null, "the next episode syncs");
tracker.Release(key!);
Check(tracker.Claim("stremio", episode) is not null, "a released episode can sync again");
Check(tracker.Claim("stremio", episode with { Season = 0, Episode = 9 }) is null, "specials never sync");
Check(tracker.Claim("stremio", episode with { Episode = null }) is null, "an episode without a number never syncs");
Check(tracker.Claim("stremio", episode with { Kind = MediaKind.Other }) is null, "other media never syncs");
Check(tracker.Claim("stremio", episode with { Episode = 6, Duration = null }) is null, "no duration, no sync");
Check(new WatchTracker(100).Claim("stremio", episode) is null, "the threshold setting is used");

Check(Json(SimklSyncPlugin.HistoryFor(episode)) ==
      """{"shows":[{"title":"Breaking Bad","ids":{"imdb":"tt0903747"},"year":2008,"use_tvdb_anime_seasons":true,"seasons":[{"number":2,"episodes":[{"number":4}]}]}]}""",
    "an imdb episode is sent by season with tvdb numbering");
Check(Json(SimklSyncPlugin.HistoryFor(movie)) ==
      """{"movies":[{"title":"Dune: Part Two","ids":{"imdb":"tt15239678"},"year":2024}]}""",
    "a movie is sent as a movie");
var anime = episode with
{
    Title = "Frieren", Season = null, Episode = 7, Year = null,
    Ids = new Dictionary<string, string> { [MediaIdKeys.Kitsu] = "46474", [MediaIdKeys.Imdb] = "tt22248376" }
};
Check(Json(SimklSyncPlugin.HistoryFor(anime)) ==
      """{"anime":[{"title":"Frieren","ids":{"kitsu":"46474"},"episodes":[{"number":7}]}]}""",
    "anime ids send a flat episode and leave out the series imdb id");
Check(Json(SimklSyncPlugin.HistoryFor(episode with { Season = null })) ==
      """{"shows":[{"title":"Breaking Bad","ids":{"imdb":"tt0903747"},"year":2008,"episodes":[{"number":4}]}]}""",
    "an episode without a season is sent flat");
Check(SimklSyncPlugin.HistoryFor(episode with { Ids = new Dictionary<string, string>() }) is null, "no ids, no sync");

Check(SimklClient.ResultOf(Parse("""{"added":{"movies":0,"shows":0,"episodes":1},"not_found":{"movies":[],"shows":[],"episodes":[]}}""")) ==
      SimklResult.Added, "an added episode is added");
Check(SimklClient.ResultOf(Parse("""{"added":{"movies":0,"shows":0,"episodes":0},"not_found":{"movies":[],"shows":[],"episodes":[]}}""")) ==
      SimklResult.AlreadyWatched, "nothing added means already watched");
Check(SimklClient.ResultOf(Parse("""{"added":{"movies":0,"shows":0,"episodes":0},"not_found":{"movies":[],"shows":[{"ids":{}}],"episodes":[]}}""")) ==
      SimklResult.NotFound, "anything not found is not found");

var setup = new Store();
Check(SimklSyncPlugin.SetupStep(setup) == 1, "setup starts with creating an app");
setup.Set(SimklSyncPlugin.ClientIdSetting, "  ");
Check(SimklSyncPlugin.SetupStep(setup) == 1, "a blank client ID is no client ID");
setup.Set(SimklSyncPlugin.ClientIdSetting, "abc123");
Check(SimklSyncPlugin.SetupStep(setup) == 2, "a client ID moves on to sign-in");
setup.Set(SimklSyncPlugin.TokenSetting, "token");
Check(SimklSyncPlugin.SetupStep(setup) is null, "a token finishes setup");

var simkl = new FakeSimkl();
var saved = new List<SimklTokens>();
var signIn = new SimklClient(new HttpClient(simkl), "abc123", null, saved.Add);
simkl.Answers.Enqueue((HttpStatusCode.OK,
    """{"device_code":"dev","user_code":"BDWP-HQPK","verification_uri":"https://simkl.com/pin","verification_uri_complete":"https://simkl.com/pin?user_code=BDWP-HQPK","expires_in":900,"interval":0}"""));
var code = await signIn.RequestCodeAsync(CancellationToken.None);
Check(code is { UserCode: "BDWP-HQPK", DeviceCode: "dev" } && code.VerificationUrl.Query == "?user_code=BDWP-HQPK", "a sign-in code opens the prefilled pin page");
Check(simkl.Queries[^1].StartsWith("?client_id=abc123&app-name=aura&app-version=", StringComparison.Ordinal) &&
      simkl.Requests[^1].StartsWith("POST /oauth2/device ", StringComparison.Ordinal) && simkl.Requests[^1].Contains("scope=media%3Aread+media%3Awrite"), "the code asks to write history and names the app");
simkl.Answers.Enqueue((HttpStatusCode.BadRequest, """{"error":"authorization_pending"}"""));
simkl.Answers.Enqueue((HttpStatusCode.BadRequest, """{"error":"slow_down"}"""));
simkl.Answers.Enqueue((HttpStatusCode.OK, """{"access_token":"at1","refresh_token":"rt","expires_in":604800,"token_type":"Bearer"}"""));
var tokens = await signIn.WaitForApprovalAsync(code with { Interval = TimeSpan.Zero }, CancellationToken.None);
Check(tokens == new SimklTokens("at1", "rt") && saved[^1] == tokens, "approval keeps and saves the tokens");
Check(simkl.Requests[^1].Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code") && simkl.Requests[^1].Contains("device_code=dev"),
    "polling uses the device grant");
simkl.Answers.Enqueue((HttpStatusCode.BadRequest, """{"error":"expired_token"}"""));
Check(await signIn.WaitForApprovalAsync(code with { Interval = TimeSpan.Zero }, CancellationToken.None) is null, "an expired code asks for a new one");

simkl.Answers.Enqueue((HttpStatusCode.Unauthorized, """{"error":"invalid_token","code":401,"message":"Access token has expired"}"""));
simkl.Answers.Enqueue((HttpStatusCode.OK, """{"access_token":"at2","refresh_token":"rt","expires_in":604800,"token_type":"Bearer"}"""));
simkl.Answers.Enqueue((HttpStatusCode.OK, """{"user":{"name":"zoe"},"account":{"id":1}}"""));
Check(await signIn.UserNameAsync(CancellationToken.None) == "zoe", "an expired access token is refreshed and the call retried");
Check(simkl.Requests[^2].Contains("grant_type=refresh_token") && simkl.Requests[^1] == "GET /users/settings Bearer at2" && saved[^1].AccessToken == "at2",
    "the refreshed token is used and saved");

simkl.Answers.Enqueue((HttpStatusCode.Unauthorized, """{"error":"invalid_token","code":401}"""));
simkl.Answers.Enqueue((HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""));
var rejected = await Throws(() => signIn.UserNameAsync(CancellationToken.None));
Check(rejected is SimklException { Unauthorized: true }, "a rejected refresh means signing in again");

simkl.Answers.Enqueue((HttpStatusCode.BadRequest, """{"error":"RATE_LIMIT"}"""));
var limited = await Throws(() => signIn.AddToHistoryAsync(SimklSyncPlugin.HistoryFor(movie)!, CancellationToken.None));
Check(limited is SimklException { Transient: true, Unauthorized: false }, "the history write lock is retried later");

string Moved(string all, string removed = "2026-01-01T00:00:00Z") =>
    $$$"""{"all":"{{{all}}}","tv_shows":{"all":"{{{all}}}","removed_from_list":"{{{removed}}}"},"anime":{"removed_from_list":null},"movies":{"removed_from_list":null} }""";
string Item(string kind, int id, string title, string status, int watched, int total, string? last, string? next, string ids, string more = "") => $$$"""
    {"added_to_watchlist_at":"2026-12-01T10:00:00Z","last_watched_at":"2026-12-19T19:48:36Z","status":"{{{status}}}","last_watched":{{{Quoted(last)}}},"next_to_watch":{{{Quoted(next)}}},
     "watched_episodes_count":{{{watched}}},"total_episodes_count":{{{total}}},"not_aired_episodes_count":0,"{{{kind}}}":{"title":"{{{title}}}","poster":"24/24273cee","year":2024,"ids":{"simkl":{{{id}}},"slug":"x",{{{ids}}} } }{{{more}}} }
    """;
string Quoted(string? text) => text is null ? "null" : $"\"{text}\"";
void Answer(string json) => simkl.Answers.Enqueue((HttpStatusCode.OK, json));

const string Saved = "2026-12-19T19:48:36Z";
var folder = Directory.CreateTempSubdirectory("simkl-checks-").FullName;
var copy = Path.Combine(folder, "list.json");
simkl = new FakeSimkl();
var site = new SimklSite(new SimklClient(new HttpClient(simkl), "abc123", new SimklTokens("at", "rt"), saved.Add), folder, 85);
var dexterItem = Item("show", 11, "Dexter", "watching", 11, 20, "S02E01", "S02E02", "\"imdb\":\"tt9\",\"tvdb\":\"79349\",\"tmdb\":\"1405\"");
Answer(Moved(Saved));
Answer($$$"""{"shows":[{{{dexterItem}}},{{{Item("show", 12, "Charmed", "notinteresting", 0, 178, null, "S01E01", "\"imdb\":\"tt8\"")}}}]}""");
Answer($$$"""{"anime":[{{{Item("show", 21, "Sword", "hold", 4, 12, "E04", "E05", "\"mal\":\"53913\",\"imdb\":\"tt7\"", ",\"anime_type\":\"tv\"")}}},{{{Item("show", 22, "Your Name", "completed", 1, 1, null, null, "\"mal\":\"32281\"", ",\"anime_type\":\"movie\"")}}}]}""");
Answer($$$"""{"movies":[{{{Item("movie", 31, "Heat", "plantowatch", 0, 0, null, null, "\"imdb\":\"tt6\"")}}}]}""");
var list = await site.ReadAsync(CancellationToken.None);
Check(simkl.Requests.Select(request => request.Split(' ')[1]).SequenceEqual(["/sync/activities", "/sync/all-items/shows", "/sync/all-items/anime", "/sync/all-items/movies"]), "the first read asks what changed, then loads each kind");
Check(list.Count == 5 && list.Select(entry => entry.Status).SequenceEqual([WatchStatus.Watching, WatchStatus.Dropped, WatchStatus.Paused, WatchStatus.Completed, WatchStatus.Planning]), "every status is read");
var dexter = list[0];
Check(dexter is { Id: "11", Title: "Dexter", Year: 2024, IsAnime: false, Progress: 11, Episodes: 20, LastWatched: { Season: 2, Number: 1 }, Next: { Season: 2, Number: 2 } }, "reads where a TV show stands");
Check(dexter.Ids[MediaIdKeys.Imdb] == "tt9" && dexter.Ids[MediaIdKeys.Simkl] == "11" && dexter.Url.AbsoluteUri == "https://simkl.com/tv/11" && dexter.PosterUrl!.Contains("24/24273cee_m.webp") && dexter.ChangedAt == DateTimeOffset.Parse(Saved), "ids, links, posters and dates are read");
Check(list[2] is { IsAnime: true, Kind: MediaKind.Episode, Next: { Season: null, Number: 5 }, Url.AbsolutePath: "/anime/21" } && list[3] is { IsAnime: true, Kind: MediaKind.Movie }, "anime has no season, and an anime movie is a movie");
Check(SimklSite.Match(list, episode with { Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt7" } }) is null && SimklSite.Match(list, episode with { Ids = new Dictionary<string, string> { [MediaIdKeys.MyAnimeList] = "53913" } })?.Id == "21", "an anime season is matched by its own id, not by the series id");
Check(list[4] is { Kind: MediaKind.Movie, Episodes: null, LastWatched: null, Url.AbsolutePath: "/movies/31" }, "a movie has no episodes");

simkl.Clear();
string Seen(string kind, int id, string status, string more) => $$$"""{"status":"{{{status}}}","last_watched_at":"2022-01-02T19:00:00Z",{{{more}}}"{{{kind}}}":{"title":"x","ids":{"simkl":{{{id}}} } } }""";
string Seasons(int season, string episodes) => $"\"seasons\":[{{\"number\":{season},\"episodes\":[{episodes}]}}],";
Answer(Moved(Saved));
Answer($$$"""{"shows":[{{{Seen("show", 11, "watching", Seasons(2, """{"number":1,"watched_at":"2021-03-01T19:00:00Z"},{"number":2,"watched_at":null},{"number":3}"""))}}},{{{Seen("show", 12, "completed", "")}}},{{{Seen("show", 13, "hold", "")}}}]}""");
Answer($$$"""{"anime":[{{{Seen("show", 21, "hold", Seasons(1, """{"number":4,"watched_at":"2021-03-02T19:00:00Z"}"""))}}}]}""");
Answer($$$"""{"movies":[{{{Seen("movie", 31, "completed", "")}}},{{{Seen("movie", 32, "plantowatch", "")}}}]}""");
var past = await site.PastAsync(null, CancellationToken.None);
Check(past.Select(watch => $"{watch.EntryId}:{watch.Episode?.Season}:{watch.Episode?.Number}:{watch.At:yyyy-MM-dd}").SequenceEqual(["11:2:1:2021-03-01", "12:::2022-01-02", "21::4:2021-03-02", "31:::2022-01-02"]), "old watch dates are read: episodes, finished shows and movies");
Check(simkl.Requests.Count == 4 && simkl.Queries.Skip(1).All(query => query.Contains("extended=full") && query.Contains("episode_watched_at=yes") && query.Contains("include_all_episodes=original")), "with the date of every episode the user marked");
simkl.Clear();
Answer(Moved(Saved));
Check((await site.PastAsync(DateTimeOffset.Parse(Saved), CancellationToken.None)).Count == 0 && simkl.Requests.Count == 1, "nothing changed, no dates loaded");
simkl.Clear();
Answer(Moved(Saved));
Answer("{}");
Check((await site.PastAsync(DateTimeOffset.Parse("2026-12-18T10:00:00Z"), CancellationToken.None)).Count == 0 && simkl.Queries[^1].Contains("date_from=2026-12-18T10%3A00%3A00Z") && simkl.Queries[^1].Contains("episode_watched_at=yes"), "later only what changed");

simkl.Clear();
site = new SimklSite(new SimklClient(new HttpClient(simkl), "abc123", new SimklTokens("at", "rt"), saved.Add), folder, 85);
Answer(Moved(Saved));
Check((await site.ReadAsync(CancellationToken.None)).Count == 5 && simkl.Requests.Single().StartsWith("GET /sync/activities", StringComparison.Ordinal), "nothing changed, nothing loaded");

simkl.Clear();
Answer(Moved("2026-12-20T08:00:00Z"));
Answer($$$"""{"shows":[{{{dexterItem.Replace(":11,\"total", ":12,\"total")}}}]}""");
list = await site.ReadAsync(CancellationToken.None);
Check(simkl.Requests.Count == 2 && simkl.Queries[^1].Contains("date_from=2026-12-19T19%3A48%3A36Z") && simkl.Queries[^1].Contains("&client_id=abc123"), "later reads ask only for changes");
Check(list.Count == 5 && list.Single(entry => entry.Id == "11").Progress == 12, "a change replaces the show");

simkl.Clear();
Answer(Moved("2026-12-20T09:00:00Z", "2026-12-20T09:00:00Z"));
Answer("{}");
Answer("""{"shows":[{"show":{"ids":{"simkl":11,"slug":"x"}}}],"movies":[{"movie":{"ids":{"simkl":31,"slug":"y"}}}]}""");
list = await site.ReadAsync(CancellationToken.None);
Check(list.Count == 2 && simkl.Queries[^1].Contains("extended=simkl_ids_only"), "a show removed on Simkl goes");

var before = File.ReadAllText(copy);
Answer(Moved("2026-12-20T10:00:00Z"));
simkl.Answers.Enqueue((HttpStatusCode.InternalServerError, "{}"));
Check(await Throws(() => site.ReadAsync(CancellationToken.None)) is SimklException && File.ReadAllText(copy) == before, "a failed read keeps the old snapshot");

simkl.Clear();
Answer("""{"added":{"movies":0,"shows":0,"episodes":2},"not_found":{"movies":[],"shows":[],"episodes":[]}}""");
Answer(Moved("2026-12-20T11:00:00Z", "2026-12-20T09:00:00Z"));
Answer($$$"""{"shows":[{{{dexterItem.Replace(":11,\"total", ":14,\"total")}}}]}""");
var changed = await site.SaveAsync(dexter, new SiteChange(WatchStatus.Watching, 14, [new(1, 10), new(2, 2)]), CancellationToken.None);
Check(simkl.Requests[0] == """POST /sync/history Bearer at {"shows":[{"title":"Dexter","ids":{"simkl":11},"seasons":[{"number":1,"episodes":[{"number":10}]},{"number":2,"episodes":[{"number":2}]}]}]}""", "episodes are sent by season");
Check(!simkl.Requests.Any(request => request.Contains("add-to-list")), "marking episodes doesn't also move the show");
Check(changed is { Id: "11", Progress: 14 }, "the saved entry comes from Simkl");

simkl.Clear();
Answer("""{"added":{"shows":[{"to":"watching"}]},"not_found":{"shows":[]}}""");
Answer(Moved("2026-12-20T12:00:00Z", "2026-12-20T09:00:00Z"));
Answer($$$"""{"shows":[{{{dexterItem}}}]}""");
changed = await site.SaveAsync(dexter, new SiteChange(WatchStatus.Completed, 20, []), CancellationToken.None);
var clock = Stopwatch.StartNew();
Check(simkl.Requests[0] == """POST /sync/add-to-list Bearer at {"shows":[{"title":"Dexter","ids":{"simkl":11},"to":"completed"}]}""", "a status alone moves the show");
Check(changed.Status == WatchStatus.Watching, "a still airing show stays Watching when Simkl says so");
Answer("""{"added":{"anime":[]},"not_found":{"anime":[{"ids":{"simkl":21}}]}}""");
Check(await Throws(() => site.SaveAsync(dexter with { Id = "21", IsAnime = true }, new SiteChange(WatchStatus.Paused, null, []), CancellationToken.None)) is SimklException, "a show Simkl doesn't find is an error");
Check(simkl.Requests[^1].EndsWith("""{"anime":[{"title":"Dexter","ids":{"simkl":21},"to":"hold"}]}""", StringComparison.Ordinal), "an anime is sent as an anime");
Answer("""{"added":{"shows":[]},"not_found":{}}""");
simkl.Answers.Enqueue((HttpStatusCode.InternalServerError, "{}"));
Check(await site.SaveAsync(dexter, new SiteChange(WatchStatus.Dropped, null, []), CancellationToken.None) is { Id: "11", Status: WatchStatus.Dropped }, "a change that arrived counts even if reading it back fails");
Check(clock.Elapsed >= TimeSpan.FromSeconds(1.9), "writes are a second apart");

simkl.Clear();
Answer(Moved("2026-12-20T12:00:00Z", "2026-12-20T09:00:00Z"));
Check(await site.FindAsync(episode with { Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt9" } }, CancellationToken.None) is { Id: "11" }, "a show on the list is found by its id");
Answer(Moved("2026-12-20T12:00:00Z", "2026-12-20T09:00:00Z"));
var fresh = await site.FindAsync(episode, CancellationToken.None);
Check(fresh is { Status: null, IsAnime: false, Title: "Breaking Bad" } && simkl.Requests.Count == 2, "an id is enough, without searching");
Answer("""{"added":{"episodes":1},"not_found":{}}""");
Answer(Moved("2026-12-20T13:00:00Z", "2026-12-20T09:00:00Z"));
Answer($$$"""{"shows":[{{{Item("show", 13, "Breaking Bad", "watching", 1, 62, "S02E04", "S02E05", "\"imdb\":\"tt0903747\"")}}}]}""");
changed = await site.SaveAsync(fresh!, new SiteChange(WatchStatus.Watching, 1, [new(2, 4)]), CancellationToken.None);
Check(changed is { Id: "13", Progress: 1 } && simkl.Requests[2].Contains("\"ids\":{\"imdb\":\"tt0903747\"}"), "a show that wasn't on the list is added by its ids");
Answer(Moved("2026-12-20T13:00:00Z", "2026-12-20T09:00:00Z"));
Check(await site.FindAsync(episode with { Title = "Nobody", Genres = ["Anime"], Season = 2, Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt7" } }, CancellationToken.None) is null, "an anime season isn't guessed from the series id");
Answer("""[{"title":"Dexter","year":2006,"endpoint_type":"tv","poster":"24/24273cee","ep_count":96,"ids":{"simkl_id":11,"slug":"dexter","tmdb":"1405"}},{"title":"Kimi no Na wa.","title_en":"Your Name","year":2016,"endpoint_type":"anime","type":"movie","poster":null,"ids":{"simkl_id":22}}]""");
var results = await site.SearchAsync("dexter & co", CancellationToken.None);
Check(results.Count == 2 && results[0] is { Id: "11", Status: WatchStatus.Watching } && results[1] is { Id: "22", Kind: MediaKind.Movie, IsAnime: true, Status: null, PosterUrl: null }, "a search knows what is on the list");
Check(results[1].OtherTitles.Contains("Your Name") && simkl.Queries[^1].Contains("q=dexter%20%26%20co"), "the search text is sent whole");

var context = new FakeContext { DataDirectory = folder };
context.Settings.Set(SimklSyncPlugin.ClientIdSetting, "abc123");
context.Settings.Set(SimklSyncPlugin.TokenSetting, "at");
simkl = new FakeSimkl();
simkl.When["GET /users/settings"] = """{"user":{"name":"zoe"}}""";
simkl.When["GET /sync/activities"] = Moved("2026-12-20T14:00:00Z", "2026-12-20T09:00:00Z");
simkl.When["GET /sync/all-items"] = $$$"""{"shows":[{{{dexterItem}}}]}""";
simkl.When["POST /sync/history"] = """{"added":{"episodes":1},"not_found":{}}""";
var plugin = new SimklSyncPlugin(new HttpClient(simkl));
await plugin.StartAsync(context, CancellationToken.None);
Check(context.Site is { Name: "Simkl", AnimeOnly: false, WatchedPercent: 80 }, "the list is there as soon as syncing starts");
var dexterEpisode = episode with { Title = "Dexter", Ids = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt9" } };
await context.Publish(dexterEpisode);
Check(await context.Reported() is { Outcome: SyncOutcome.Synced, Entry: { Id: "11", Progress: 11 } }, "a synced episode is reported with its entry");
simkl.When["POST /sync/history"] = """{"added":{"episodes":0},"not_found":{}}""";
context.Picked = "11";
await context.Publish(episode with { Title = "Other name", Ids = new Dictionary<string, string>() });
Check(await context.Reported() is { Outcome: SyncOutcome.AlreadyThere, Entry.Id: "11" }, "an episode the site already has is reported");
Check(simkl.Requests.Any(request => request.Contains("""{"simkl":11},"seasons":[{"number":2,"episodes":[{"number":4}]}]""")), "a picked match is used");
context.Picked = null;
await context.Publish(episode with { Title = "No ids", Ids = new Dictionary<string, string>() });
Check(await context.Reported() is { Outcome: SyncOutcome.NoMatch }, "a show without ids is reported");
simkl.When["POST /sync/history"] = """{"added":{"episodes":0},"not_found":{"shows":[{}]}}""";
await context.Publish(dexterEpisode with { Episode = 5 });
Check(await context.Reported() is { Outcome: SyncOutcome.NoMatch }, "a show Simkl doesn't know is reported");
simkl.Offline = true;
await context.Publish(dexterEpisode with { Episode = 6 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed }, "an unreachable site is reported");
simkl.Offline = false;
simkl.When.Clear();
simkl.Answers.Enqueue((HttpStatusCode.Unauthorized, """{"error":"invalid_token"}"""));
await context.Publish(dexterEpisode with { Episode = 7 });
Check(await context.Reported() is { Outcome: SyncOutcome.Failed } && context.Site is null, "a rejected sign-in takes the list away");
await plugin.StopAsync(CancellationToken.None);
Check(File.Exists(copy), "the copy of the list is kept");
context.Settings.Set(SimklSyncPlugin.TokenSetting, "");
plugin = new SimklSyncPlugin(new HttpClient(new FakeSimkl { Offline = true }));
await plugin.StartAsync(context, CancellationToken.None);
Check(!File.Exists(copy), "signing out deletes the copy");
await plugin.StopAsync(CancellationToken.None);
Directory.Delete(folder, recursive: true);

Console.WriteLine("All Simkl sync checks passed.");

static string Json(System.Text.Json.Nodes.JsonObject? json) => json?.ToJsonString() ?? "null";

static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

static async Task<Exception?> Throws(Func<Task> action)
{
    try
    {
        await action();
        return null;
    }
    catch (Exception exception)
    {
        return exception;
    }
}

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

sealed class FakeSimkl : HttpMessageHandler
{
    public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

    public List<string> Requests { get; } = [];

    public List<string> Queries { get; } = [];

    public Dictionary<string, string> When { get; } = [];

    public bool Offline { get; set; }

    public void Clear()
    {
        Requests.Clear();
        Queries.Clear();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : $" {await request.Content.ReadAsStringAsync(cancellationToken)}";
        var bearer = request.Headers.Authorization is { } auth ? $" Bearer {auth.Parameter}" : "";
        var line = $"{request.Method} {request.RequestUri!.AbsolutePath}{bearer}{body}";

        lock (Requests)
        {
            Requests.Add(line);
            Queries.Add(request.RequestUri.Query);
        }

        if (Offline)
            throw new HttpRequestException("offline");

        if (When.FirstOrDefault(entry => line.StartsWith(entry.Key, StringComparison.Ordinal)).Value is { } known)
            return new HttpResponseMessage { Content = new StringContent(known) };

        var (status, json) = Answers.Dequeue();

        return new HttpResponseMessage(status) { Content = new StringContent(json) };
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

    public required string DataDirectory { get; init; }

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
