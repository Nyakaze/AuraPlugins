#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.AniListSync/Aura.Presence.AniListSync.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj
#:project ../../AuraPresence/services/Aura.Presence.Services.AniList/Aura.Presence.Services.AniList.csproj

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

Console.WriteLine("All AniList sync checks passed.");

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
