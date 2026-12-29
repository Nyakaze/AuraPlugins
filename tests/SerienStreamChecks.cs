#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.SerienStream/Aura.Presence.SerienStream.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using Aura.Presence.SerienStream;
using Aura.Presence.Sdk;

const string episodePage = """
<html><head><title>Shadowhunters: The Mortal Instruments</title></head><body>
<nav class="breadcrumb"><a href="/serie/shadowhunters-the-mortal-instruments">Shadowhunters: The Mortal In...</a></nav>
<div class="row"><div class="col-12">
  <h1 class="h2 mb-1 fw-bold">
    <span>Shadowhunters: The Mortal Instruments</span>
  </h1>
  <article><h2 class="h4 mb-1">S02E01: Schuldiges Blut (This Guilty Blood)</h2></article>
</div></div>
<aside><a href="/serie/shadowhunters-the-mortal-instruments/staffel-2/episode-2">S02E02: Tor zur Finsternis</a></aside>
</body></html>
""";
const string seriesPage = """
<h1>Shadowhunters: The Mortal Instruments</h1>
<p class="text-muted"><a href="/jahr/2016">2016</a> - <a href="/jahr/2019">2019</a> • FSK 16 •
<a href="https://www.imdb.com/title/tt4145054/" target="_blank" rel="noopener">IMDb</a></p>
""";
const string domainsPage = """<script type="module" crossorigin src="/assets/index-BGeiB5lt.js"></script>""";
const string domainsScript = """
o.src="https://serienstream.to/public/js/censorship-check.js?v="+Date.now();
o=[{name:"SerienStream.to",url:"https://serienstream.to",description:"Hauptdomain"},{name:"IP",url:"http://186.2.175.5",description:"Proxy"},
{name:"SerienStream.cx",url:"https://serienstream.cx/",description:"Alternative"},{name:"Again",url:"https://SerienStream.to"}];
steps:["Öffne den Browser und gehe zu http://fritz.box"]
""";

var address = new Uri("http://serienstream.to/serie/shadowhunters-the-mortal-instruments/staffel-2/episode-1?autoplay=1");
Check(SerienStreamPage.Episode(address) == ("shadowhunters-the-mortal-instruments", 2, 1), "episode from the address");
Check(SerienStreamPage.Episode(new Uri("https://serienstream.cx/serie/dark/staffel-10/episode-12/")) == ("dark", 10, 12), "trailing slash and two digits");
Check(SerienStreamPage.Episode(new Uri("https://serienstream.to/serie/shadowhunters-the-mortal-instruments/staffel-2")) is null, "a season page is no episode");
Check(SerienStreamPage.Episode(new Uri("https://serienstream.to/")) is null, "the start page is no episode");

Check(SerienStreamPage.ShowName(episodePage) == "Shadowhunters: The Mortal Instruments", $"show name: {SerienStreamPage.ShowName(episodePage)}");
Check(SerienStreamPage.ShowName("<h1>Grey&#039;s Anatomy &amp; More</h1>") == "Grey's Anatomy & More", "show name entities");
Check(SerienStreamPage.ShowName(null) is null && SerienStreamPage.ShowName("<p>Sign in</p>") is null, "no show name");
Check(SerienStreamPage.NameFromSlug("shadowhunters-the-mortal-instruments") == "Shadowhunters The Mortal Instruments", "name from the address");

Check(SerienStreamPage.EpisodeTitle(episodePage, 2, 1) == "Schuldiges Blut (This Guilty Blood)", $"episode title: {SerienStreamPage.EpisodeTitle(episodePage, 2, 1)}");
Check(SerienStreamPage.EpisodeTitle(episodePage, 2, 2) == "Tor zur Finsternis", "the title of the asked episode");
Check(SerienStreamPage.EpisodeTitle(episodePage, 3, 1) is null && SerienStreamPage.EpisodeTitle(null, 2, 1) is null, "no episode title");

Check(SerienStreamPage.ImdbId(seriesPage) == "tt4145054", "imdb id");
Check(SerienStreamPage.ImdbId(episodePage) is null && SerienStreamPage.ImdbId(null) is null, "no imdb id");

Check(SerienStreamPage.ScriptPath(domainsPage) == "/assets/index-BGeiB5lt.js", "serien.domains script");
Check(SerienStreamPage.ScriptPath("<html></html>") is null, "no script");
Check(SerienStreamPage.Hosts(domainsScript).SequenceEqual(["serienstream.to", "186.2.175.5", "serienstream.cx"]),
    $"mirror hosts: {string.Join(", ", SerienStreamPage.Hosts(domainsScript))}");
Check(SerienStreamPage.Hosts(null).Count == 0, "no mirror hosts");
Check(SerienStreamPlugin.KnownHosts.SequenceEqual(["serienstream.to", "serienstream.cx", "s.to", "186.2.175.5"]), "built-in hosts");

var minutes = TimeSpan.FromMinutes(1);
var playing = new BrowserVideo(10 * minutes, 42 * minutes, false);
var paused = playing with { Paused = true };
BrowserPage Page(string url, BrowserVideo? video, bool active = false) => new(url, new Uri(url), "", active, video);
var series = Page("https://serienstream.to/serie/dark", playing, true);
var pausedTab = Page("https://serienstream.cx/serie/dark/staffel-1/episode-1", paused, true);
var playingTab = Page("https://serienstream.to/serie/dark/staffel-1/episode-2", playing);
var noVideo = Page("https://serienstream.to/serie/dark/staffel-1/episode-3", null, true);
Check(SerienStreamPlugin.Pick([series, pausedTab, playingTab, noVideo]) == playingTab, "a playing episode wins");
Check(SerienStreamPlugin.Pick([series, pausedTab, noVideo]) == pausedTab, "a paused episode still counts");
Check(SerienStreamPlugin.Pick([series, noVideo]) is null, "no card without a video");

var episode = SerienStreamPlugin.ToNowPlaying("Shadowhunters: The Mortal Instruments", 2, 1, "Schuldiges Blut (This Guilty Blood)", "tt4145054", playing);
Check(episode is { Title: "Shadowhunters: The Mortal Instruments", Kind: MediaKind.Episode, Season: 2, Episode: 1, State: PlaybackState.Playing },
    "episode media");
Check(episode.EpisodeTitle == "Schuldiges Blut (This Guilty Blood)" && episode.Position == 10 * minutes && episode.Duration == 42 * minutes,
    "episode title and time");
Check(episode.Ids[MediaIdKeys.Imdb] == "tt4145054" && episode.PosterUrl == "https://images.metahub.space/poster/medium/tt4145054/img",
    "imdb id and poster");
var unknown = SerienStreamPlugin.ToNowPlaying("Dark", 1, 3, null, null, paused);
Check(unknown.Ids.Count == 0 && unknown.PosterUrl is null && unknown.State == PlaybackState.Paused, "no imdb id, no poster, no tracker ids");

Check(SerienStreamPlugin.StateLine(episode) == "S02E01", "state line");
Check(SerienStreamPlugin.StateLine(unknown) == "S01E03 - Paused", "paused state line");
Check(SerienStreamPlugin.StateLine(unknown, true) == "Paused", "the paused-only option replaces the episode");
Check(SerienStreamPlugin.StateLine(episode, true) == "S02E01", "the paused-only option keeps the episode while playing");

var now = DateTimeOffset.UtcNow;
Check(!SerienStreamPlugin.HidesActivity(false, now - 10 * minutes, now), "hide off keeps a long pause");
Check(!SerienStreamPlugin.HidesActivity(true, now - 4 * minutes, now), "hide waits 5 minutes");
Check(SerienStreamPlugin.HidesActivity(true, now - 5 * minutes, now), "hide after 5 minutes");
Check(!SerienStreamPlugin.HidesActivity(true, null, now), "playing is never hidden");

Console.WriteLine("All SerienStream checks passed.");

static void Check(bool condition, string name)
{
    if (condition)
        return;

    Console.Error.WriteLine($"FAIL: {name}");
    Environment.Exit(1);
}
