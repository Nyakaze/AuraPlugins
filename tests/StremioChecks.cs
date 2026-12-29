#:property TargetFramework=net10.0-windows10.0.19041.0
#:project ../plugins/Aura.Presence.Stremio/Aura.Presence.Stremio.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj
#:project ../../AuraPresence/services/Aura.Presence.Services.AniList/Aura.Presence.Services.AniList.csproj
#:project ../../AuraPresence/services/Aura.Presence.Services.Chromium/Aura.Presence.Services.Chromium.csproj
#:project ../../AuraPresence/services/Aura.Presence.Services.Cinemeta/Aura.Presence.Services.Cinemeta.csproj

using Aura.Presence.Sdk;
using Aura.Presence.Stremio;
using Aura.Presence.Services.AniList;

var fansub = ReleaseName.Parse("[Judas] Shinja Zero - S01E04.mkv");
Check(fansub is { Title: "Shinja Zero", Season: 1, Episode: 4, FansubStyle: true }, "fansub release with SxxEyy");

var scene = ReleaseName.Parse("eternally.yours.s01e04.1080p.web.h264-cakes%255BEZTVx.to%255D.mkv");
Check(scene is { Title: "Eternally Yours", Season: 1, Episode: 4, FansubStyle: false }, "double-encoded scene release");

var absolute = ReleaseName.Parse("[SubsPlease] Frieren - 12 (1080p) [ABCD1234].mkv");
Check(absolute is { Title: "Frieren", Season: null, Episode: 12, FansubStyle: true }, "anime absolute episode");

var movie = ReleaseName.Parse("Dune.Part.Two.2024.2160p.WEB-DL.mkv");
Check(movie is { Title: "Dune Part Two", Season: null, Episode: null }, "movie release");

var debrid = ReleaseName.Parse("EKAYWwFRO9u-Ji4T?name=As+a+Reincarnated+Aristocrat,+I'll+Use+My+Appraisal+Skill+to+Rise+in+the+World");
Check(debrid is { Title: "As a Reincarnated Aristocrat, I'll Use My Appraisal Skill to Rise in the World", Episode: null }, "debrid name parameter");

var dotted = ReleaseName.Parse("abc?name=Mr.+Robot+S02E03");
Check(dotted is { Title: "Mr Robot", Season: 2, Episode: 3 }, "name parameter keeps dotted titles");

var token = ReleaseName.Parse("T-tQZwfxGtdBm_NafX6D9dKYRd8aQHmoCtHOFlhFDChE5Bi8OJ8trI-kHP7lGX_ZD5bEUNv6wubYcUTWL6O673iCcQ.FdNYx3QIqZwXqLrEPvR");
Check(token is { HasTitle: false, Episode: null }, "opaque stream token has no title");

var encoded = ReleaseName.Parse("%255BIronclad%255D%2520Yasei%2520no%2520Last%2520Boss%2520ga%2520Arawareta%2521%2520-%2520S02E01%2520%255BWEB.1080p.AV1%255D.mkv");
Check(encoded is { Title: "Yasei no Last Boss ga Arawareta!", Season: 2, Episode: 1, FansubStyle: true }, "double-encoded fansub release");

var series = StremioVideoId.Parse("tt28313387:2:5");
Check(series.Ids[MediaIdKeys.Imdb] == "tt28313387" && series.Season == 2 && series.Episode == 5, "imdb series id");

var anime = StremioVideoId.Parse("kitsu:46474:7");
Check(anime.Ids[MediaIdKeys.Kitsu] == "46474" && anime.Season is null && anime.Episode == 7, "kitsu episode id");

var library = StremioLibrary.Parse("""
    {"uid":"u","items":{
      "tt43650265":{"_id":"tt43650265","name":"Full Clearing Another World under a Goddess with Zero Believers","type":"series","poster":"p1","_mtime":"2026-11-17T10:39:41.071Z","state":{"video_id":"tt43650265:1:4"}},
      "tt33078239":{"_id":"tt33078239","name":"Eternally Yours","type":"series","poster":"p2","_mtime":"2026-11-17T10:46:29.199Z","state":{"video_id":"tt33078239:1:4"}},
      "tt0000001":{"_id":"tt0000001","name":"Never Watched","type":"movie","_mtime":"2026-11-17T11:00:00Z","state":{"video_id":null}}}}
    """);
Check(library is { Name: "Eternally Yours", VideoId: "tt33078239:1:4" }, "latest watched library entry");

var stale = new LibraryEntry("tt43650265:1:4", "Full Clearing Another World under a Goddess with Zero Believers", "series", null,
    DateTimeOffset.Parse("2026-11-17T10:39:41Z"));
Check(!StremioLibrary.Matches(stale, scene), "old entry for another show is not matched");
Check(StremioLibrary.Matches(library!, scene), "entry for the same show is matched");
Check(!StremioLibrary.Matches(library!, ReleaseName.Parse("Eternally.Yours.S01E05.mkv")), "episode mismatch is rejected");
Check(!StremioLibrary.Matches(stale, fansub), "romaji file name alone does not match the english entry");
Check(StremioLibrary.Matches(stale, fansub, "Full Clearing Another World under a Goddess with Zero Believers"), "looked-up english title matches the entry");

const string niaListon = "Kyouran Reijou Nia Liston: Byoujaku Reijou ni Tenseishita kami-goroshi no Bujin no Kareinaru Musou Roku";
var titleLine = StremioPlugin.ReleaseOf($"{niaListon} - The Restless Summer Break (1x9)");
Check(titleLine is { Title: niaListon, Season: 1, Episode: 9, FansubStyle: false }, "stremio's title line gives the show, season and episode");
Check(StremioPlugin.ReleaseOf("[Judas] Shinja Zero - S01E04.mkv") == fansub, "a file name is still read as a release");
Check(StremioLibrary.Matches(new LibraryEntry("tt41296544:1:9", niaListon, "series", null, DateTimeOffset.UnixEpoch), titleLine),
    "the title line matches stremio's library entry by name");
Check(!StremioLibrary.Matches(new LibraryEntry("tt41296544:1:8", niaListon, "series", null, DateTimeOffset.UnixEpoch), titleLine),
    "the previous episode's library entry is not matched");

var niaOnAniList = new AniListMedia(206949, AniListMediaType.Anime, "Kyouran Reijou Nia Liston", "Nia Liston: The Merciless Maiden");
Check(!StremioPlugin.AniListAccepts(titleLine, niaOnAniList), "stremio's long light novel name alone is not anilist's name");
Check(StremioPlugin.AniListNames(niaListon).Any(name => StremioPlugin.AniListAccepts(titleLine with { Title = name }, niaOnAniList)),
    "the name before the colon finds anilist's shorter name");
Check(StremioPlugin.AniListNames("Frieren").SequenceEqual(["Frieren"]), "a name without a colon is searched once");
Check(StremioPlugin.AniListAccepts(new ReleaseName("Magic Repo Man: Dumped by My Party, I'll Cash in with a Cute Support Fairy", 1, 1, false),
    new AniListMedia(202250, AniListMediaType.Anime, null, "Magic Repo Man: Dumped by My Party, I’ll Cash In With a Cute Support Fairy")),
    "anilist accepts stremio's exact name across punctuation and case");
Check(!StremioPlugin.AniListAccepts(new ReleaseName("Dark", 1, 1, false),
    new AniListMedia(2025, AniListMediaType.Anime, "Darker than Black: Kuro no Keiyakusha", "Darker than Black")), "anilist needs the exact name");
var kaijuSeason2 = new ReleaseName("Kaijuu 8-gou", 2, 3, false);
Check(StremioPlugin.AniListAccepts(kaijuSeason2, new AniListMedia(3, AniListMediaType.Anime, "Kaijuu 8-gou 2nd Season", "Kaiju No. 8 Season 2")),
    "a later season takes anilist's entry for that season");
Check(!StremioPlugin.AniListAccepts(kaijuSeason2, new AniListMedia(4, AniListMediaType.Anime, "Kaijuu 8-gou", "Kaiju No. 8")),
    "a later season never takes the first season's entry");
Check(StremioPlugin.AniListAccepts(ReleaseName.Parse("[Judas] Nia Liston - S01E08.mkv"), niaOnAniList), "fansub file names still match loosely");

Check(Aura.Presence.Services.Cinemeta.CinemetaClient.NamesMatch("Dune Part Two", "Dune: Part Two"), "cinemeta name match ignores punctuation");
Check(!Aura.Presence.Services.Cinemeta.CinemetaClient.NamesMatch("Dune Part Two", "Arrival"), "cinemeta name mismatch");

Check(AniListClient.TitlesMatch("Frieren: Beyond Journey's End Season 2", null, "Frieren: Beyond Journey's End"), "anilist title match");
Check(!AniListClient.TitlesMatch("Breaking Bad", "Bokura no", null), "anilist title mismatch");

var show = new NowPlaying { Title = "As a Reincarnated Aristocrat", Kind = MediaKind.Episode, Season = 3, Episode = 2 };
Check(StremioPlugin.StateLine(show) == "S03E02", "episode state line");

var entryIds = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt41296544" };
var lookupIds = new Dictionary<string, string> { [MediaIdKeys.AniList] = "206949", [MediaIdKeys.Imdb] = "tt41296544" };
Check(StremioPlugin.MergeIds(entryIds, lookupIds).GetValueOrDefault(MediaIdKeys.AniList) == "206949", "a lookup of the same show adds its anilist id");
Check(!StremioPlugin.MergeIds(entryIds, new Dictionary<string, string> { [MediaIdKeys.AniList] = "1", [MediaIdKeys.Imdb] = "tt1" }).ContainsKey(MediaIdKeys.AniList),
    "a lookup of another show adds nothing");
Check(!StremioPlugin.MergeIds(entryIds, new Dictionary<string, string> { [MediaIdKeys.AniList] = "1" }).ContainsKey(MediaIdKeys.AniList),
    "a lookup without an imdb id can't be confirmed");
Check(StremioPlugin.StateLine(show with { State = PlaybackState.Paused }) == "S03E02 - Paused", "paused episode state line");
Check(StremioPlugin.StateLine(show with { State = PlaybackState.Paused }, true) == "Paused", "the paused-only option replaces the episode");
Check(StremioPlugin.StateLine(show with { State = PlaybackState.Playing }, true) == "S03E02", "the paused-only option keeps the episode while playing");
Check(StremioPlugin.StateLine(show with { Kind = MediaKind.Other }) is null, "an unknown episode shows no made-up label");
Check(StremioPlugin.StateLine(show with { Kind = MediaKind.Other, State = PlaybackState.Paused }) == "Paused", "an unknown episode still shows pause");
Check(StremioPlugin.StateLine(show with { Kind = MediaKind.Movie, Year = 2024 }) == "Movie (2024)", "movie state line");

var pausedAt = DateTimeOffset.Parse("2026-11-18T12:00:00Z");
Check(!StremioPlugin.HidesActivity(true, pausedAt, pausedAt.AddMinutes(4.9)), "a short pause keeps the activity");
Check(StremioPlugin.HidesActivity(true, pausedAt, pausedAt.AddMinutes(5)), "5 minutes paused hides the activity");
Check(!StremioPlugin.HidesActivity(false, pausedAt, pausedAt.AddHours(1)), "a long pause keeps the activity when the option is off");
Check(!StremioPlugin.HidesActivity(true, null, pausedAt), "playing shows the activity");

var playerText = PlayerTitle.Parse("The Iceblade Sorcerer Shall Rule the World - The Boy Who Is the World's Strongest Sorcerer Dons a Mask... Again (2x2)");
Check(playerText is { Show: "The Iceblade Sorcerer Shall Rule the World", EpisodeName: "The Boy Who Is the World's Strongest Sorcerer Dons a Mask... Again", Season: 2, Episode: 2 },
    "player text gives show, episode name, season and episode");
Check(PlayerTitle.Parse("Frieren (1x13)") is { Show: "Frieren", EpisodeName: null, Season: 1, Episode: 13 }, "player text without an episode name");
Check(PlayerTitle.Parse("Dune: Part Two") is null, "player text of a movie has no episode");
Check(PlayerTitle.Parse("00:24:15") is null, "player times are not titles");

var devilsCrest = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt41054228" };
var otherShow = new Dictionary<string, string> { [MediaIdKeys.Imdb] = "tt0000001" };
Check(StremioPlugin.KnownTitle("Demonzu Kuresto", devilsCrest, "Devils' Crest", devilsCrest) == "Devils' Crest", "the looked-up title wins for the same show");
Check(StremioPlugin.KnownTitle("Demonzu Kuresto", devilsCrest, "Other Show", otherShow) == "Demonzu Kuresto", "the library name wins when the lookup found another show");
Check(StremioPlugin.KnownTitle("Demonzu Kuresto", devilsCrest, null, null) == "Demonzu Kuresto", "the library name is kept without a lookup");
Check(StremioPlugin.KnownTitle(null, null, "Devils' Crest", devilsCrest) == "Devils' Crest", "the looked-up title is used before the library entry");

Console.WriteLine("All Stremio checks passed.");

static void Check(bool condition, string what)
{
    if (condition)
        return;

    Console.Error.WriteLine($"FAILED: {what}");
    Environment.Exit(1);
}
