#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.Apex/Aura.Presence.Apex.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using Aura.Presence.Apex;
using Aura.Presence.Sdk;

var start = DateTimeOffset.Parse("2026-12-13T21:00:00Z");
var all = new CardOptions(true, true, true, true);

var match = new Dictionary<string, string>
{
    ["status"] = "#RICHPRESENCE_PLAYING_MULTIPLAYER_SQUADSLEFT",
    ["gamemode"] = "#PL_TRIO",
    ["level"] = "#MP_RR_DISTRICT_MU1_NIGHT",
    ["squadsleft"] = "13",
    ["steam_player_group_size"] = "3"
};

Check(ApexPlugin.Phase(match) == ApexPhase.Match, "squads left is a match");
var card = ApexPlugin.Card(match, start, all);
Check(card is { Kind: ActivityKind.Playing, Name: "Apex Legends", Details: "Trios - E-District", State: "13 squads left" } &&
      card.Party == new PresenceParty(3, 3) && card.StartedAt == start &&
      card.LargeImage == new PresenceImage(ApexPlugin.IconUrl, "E-District"), "the match card from a real Steam read");
Check(ApexPlugin.IconUrl.Length <= 256, "the icon URL fits Aura's limit");

var lobby = new Dictionary<string, string> { ["status"] = "#RICHPRESENCE_PARTY_LOBBY", ["gamemode"] = "#PL_DUO", ["steam_player_group_size"] = "2" };
Check(ApexPlugin.Phase(lobby) == ApexPhase.Lobby && ApexPlugin.Phase(new Dictionary<string, string> { ["status"] = "#RICHPRESENCE_PARTY_LOBBY_N_N" }) == ApexPhase.Lobby,
    "both lobby tokens are the lobby");
Check(ApexPlugin.Card(lobby, start, all) is { Details: "Lobby - Duos", State: null, Party: { Size: 2, Max: 2 } }, "the lobby card names the mode and a duo party");

Check(ApexPlugin.Card(new Dictionary<string, string> { ["status"] = "#PL_FIRINGRANGE", ["steam_player_group_size"] = "1" }, start, all) is
      { Details: "Firing Range", Party: { Size: 1, Max: 3 } }, "the Firing Range");
Check(ApexPlugin.Card(new Dictionary<string, string> { ["status"] = "#PL_TRAINING" }, start, all) is { Details: "Training", Party: null }, "training");
Check(ApexPlugin.Card(new Dictionary<string, string> { ["status"] = "#MAINMENU" }, start, all).Details == "In the menu", "the main menu");

var deathmatch = new Dictionary<string, string>
{
    ["status"] = "#RICHPRESENCE_PLAYING_MULTIPLAYER_TEAMSCORES2",
    ["gamemode"] = "#TDM_NAME",
    ["level"] = "#mp_rr_arena_habitat",
    ["friendlyscore"] = "20",
    ["enemyscore"] = "14"
};
Check(ApexPlugin.Card(deathmatch, start, all) is { Details: "Team Deathmatch - Habitat 4", State: "20 - 14" }, "team scores");

var legendSelect = new Dictionary<string, string> { ["status"] = "#RICHPRESENCE_PLAYING_MULTIPLAYER_SHORT", ["gamemode"] = "#PL_TRIO", ["level"] = "#mp_rr_canyonlands_mu3" };
Check(ApexPlugin.Phase(legendSelect) == ApexPhase.Match && ApexPlugin.Card(legendSelect, start, all) is { Details: "Trios - Kings Canyon", State: null },
    "any playing status is a match, and map suffixes are dropped");

var plain = ApexPlugin.Card(null, start, all);
Check(ApexPlugin.Phase(null) == ApexPhase.None && plain is { Name: "Apex Legends", Details: null, State: null, Party: null } &&
      plain.LargeImage == new PresenceImage(ApexPlugin.IconUrl, "Apex Legends") && plain.StartedAt == start, "without Steam data the card is the plain one");
Check(ApexPlugin.Phase(new Dictionary<string, string> { ["status"] = "#SOMETHING_NEW", ["gamemode"] = "#PL_TRIO" }) == ApexPhase.None &&
      ApexPlugin.Card(new Dictionary<string, string> { ["status"] = "#SOMETHING_NEW" }, start, all).Details is null, "an unknown status shows the plain card");

Check(ApexPlugin.ModeName("#PL_QUADS") == "Quads" && ApexPlugin.ModeName("#GAME_MODE_CONTROL") == "Control" && ApexPlugin.ModeName("#PL_RANKED_LEAGUES") == "Ranked",
    "modes not in the table are tidied, known ones are renamed");
Check(ApexPlugin.MapName("#mp_rr_new_place_mu2_night") == "New Place" && ApexPlugin.MapName("#MP_RR_DESERTLANDS_HU") == "World's Edge" &&
      ApexPlugin.MapName("#control_map_name_lab") == "Hammond Labs", "maps not in the table are tidied, known ones are renamed");
Check(ApexPlugin.ModeName(null) is null && ApexPlugin.MapName("") is null && ApexPlugin.MapName("#") is null, "nothing in, nothing out");

var bigParty = new Dictionary<string, string>(match) { ["steam_player_group_size"] = "4" };
Check(ApexPlugin.Card(bigParty, start, all).Party == new PresenceParty(4, 4), "a party bigger than the mode raises the maximum");
Check(ApexPlugin.Card(new Dictionary<string, string>(match) { ["steam_player_group_size"] = "0" }, start, all).Party is null &&
      ApexPlugin.Card(new Dictionary<string, string>(match) { ["steam_player_group_size"] = "x" }, start, all).Party is null, "no party without a size");

var hidden = ApexPlugin.Card(match, start, new CardOptions(false, false, false, false));
Check(hidden is { Details: "In a match", State: null, Party: null, StartedAt: null } && hidden.LargeImage?.Text == "Apex Legends", "each part can be turned off");
Check(ApexPlugin.Card(lobby, start, all with { Match = false }).Details == "Lobby", "the lobby without the mode");
Check(ApexPlugin.Card(match, start, all with { Progress = false }) is { Details: "Trios - E-District", State: null }, "the match without squads left");

Dictionary<string, string> Squads(int left) => new(match) { ["squadsleft"] = left.ToString() };
var loading = new Dictionary<string, string> { ["status"] = "#RICHPRESENCE_PLAYING_MULTIPLAYER_SHORT", ["gamemode"] = "#PL_TRIO", ["level"] = "#MP_RR_DIVIDED_MOON" };
var clock = new MatchClock();
clock.Update(Squads(10), start);
Check(clock.Start == start, "a match starts when it is first seen");
clock.Update(Squads(9), start.AddMinutes(1));
clock.Update(loading, start.AddMinutes(2));
Check(clock.Start == start, "fewer squads and the end of a match keep the match's start");
clock.Update(loading, start.AddMinutes(3));
clock.Update(Squads(20), start.AddMinutes(4));
Check(clock.Start == start.AddMinutes(2), "more squads than before is a new match, which started when it began loading");
clock.Update(lobby, start.AddMinutes(10));
Check(clock.Start == start.AddMinutes(10), "the lobby starts its own time");
clock.Update(Squads(20), start.AddMinutes(11));
Check(clock.Start == start.AddMinutes(11), "a match after the lobby starts when it is seen");

Check(ApexSteam.Parse("Setting breakpad minidump AppID = 1172470") is null, "Steam's own output isn't an answer");
Check(ApexSteam.Parse("apex-presence") is { Count: 0 }, "an empty answer is no status, not a failure");
Check(ApexSteam.Parse("apex-presence\tstatus=#PL_TRAINING\tlevel=a=b") is { Count: 2 } parsed && parsed["status"] == "#PL_TRAINING" && parsed["level"] == "a=b", "an answer becomes the card's values");

using (var broken = new ApexSteam(Path.Combine(Path.GetTempPath(), "no-apex-here"), 1))
{
    var failure = await Record(() => broken.ReadAsync(CancellationToken.None));
    Check(failure is IOException { Message: var message } && message.Contains("ended with code"), $"a helper that can't reach Steam ends and says so, got {failure}");
}

if (ApexSteam.SteamAccount() is { } account && ApexSteam.InstallFolder() is { } folder)
{
    using var steam = new ApexSteam(folder, account);
    var first = await steam.ReadAsync(CancellationToken.None);
    await steam.ReadAsync(CancellationToken.None);
    Check(!System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>().Any(module => module.ModuleName.StartsWith("steam", StringComparison.OrdinalIgnoreCase)),
        "Steam's library stays out of this process, so Steam never takes Aura for Apex");
    Check(!first.ContainsKey("nucleusId") && !first.ContainsKey("steam_player_group"), "only the card's keys are read");
    var live = ApexPlugin.Card(first, start, all);
    Console.WriteLine($"Live Steam read: {live.Details} | {live.State} | party {live.Party?.Size}");
}
else
{
    Console.WriteLine("Steam isn't running Apex; skipped the live read.");
}

Console.WriteLine("All Apex checks passed.");

static async Task<Exception?> Record(Func<Task> action)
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
