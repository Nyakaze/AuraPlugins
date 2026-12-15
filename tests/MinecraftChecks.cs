#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.Minecraft/Aura.Presence.Minecraft.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using System.Net;
using System.Net.Sockets;
using System.Text;
using Aura.Presence.Minecraft;
using Aura.Presence.Sdk;

static string Forge(string logger, string text) => $"[15Dec2026 20:30:28.392] [Render thread/INFO] [{logger}/]: {text}";
static string Fabric(string text) => $"[16:57:43] [Render thread/INFO]: {text}";

var start = DateTimeOffset.Parse("2026-12-15T20:10:33Z");
var menu = new MinecraftPlace(PlaceKind.Menu);

var log = new MinecraftLog("unused");
log.Read(Forge("Iris", "Creating pipeline for dimension minecraft:overworld"), start);
Check(log.Place == menu, "Iris warming up behind the menu isn't a world");
log.Read(Forge("net.minecraft.client.gui.screens.ConnectScreen", "Connecting to play.example.net, 25565"), start);
Check(log.Place == new MinecraftPlace(PlaceKind.Server, "play.example.net", 25565), "connecting puts you on a server");
log.Read(Forge("Iris", "Reloading pipeline on dimension change: minecraft:overworld => minecraft:overworld"), start);
Check(log.Place.Dimension == "minecraft:overworld", "Iris names the dimension you join in");
log.Read(Forge("Iris", "Reloading pipeline on dimension change: minecraft:overworld => minecraft:the_end"), start);
Check(log.Place is { Kind: PlaceKind.Server, Dimension: "minecraft:the_end" }, "a dimension change is followed");

log.Read(Forge("ChunkBuilder", "Stopping worker threads"), start);
log.Settle(start.AddSeconds(1));
log.Read(Forge("ChunkBuilder", "Started 10 worker threads"), start.AddSeconds(1));
log.Settle(start.AddSeconds(30));
Check(log.Place is { Kind: PlaceKind.Server, Dimension: "minecraft:the_end" }, "chunk workers that start again are a reload");
log.Read(Forge("ChunkBuilder", "Stopping worker threads"), start.AddSeconds(40));
log.Settle(start.AddSeconds(47));
Check(log.Place.Kind == PlaceKind.Server, "seconds after the workers stop it may still be a move between a network's servers");
log.Settle(start.AddSeconds(50));
Check(log.Place == menu, "workers that stay stopped mean you left the world");
log.Read(Forge("Iris", "Reloading pipeline on dimension change: minecraft:the_end => minecraft:overworld"), start.AddSeconds(51));
Check(log.Place == menu, "Iris in the menu stays in the menu");
log.Read(Forge("ChunkBuilder", "Started 10 worker threads"), start.AddSeconds(52));
Check(log.Place == new MinecraftPlace(PlaceKind.Server, "play.example.net", 25565, "minecraft:overworld"), "workers that start without a new connection mean a slow move on the same server");
log.Read(Forge("ChunkBuilder", "Stopping worker threads"), start.AddSeconds(53));

log.Read(Fabric("Connecting to mc.example.net, 25570"), start.AddSeconds(70));
log.Settle(start.AddSeconds(90));
Check(log.Place == new MinecraftPlace(PlaceKind.Server, "mc.example.net", 25570), "Fabric's shorter lines work, and a stop before joining is forgotten");
log.Read("[16:58:01] [Render thread/WARN]: Client disconnected with reason: Server closed", start.AddSeconds(95));
Check(log.Place == menu, "being disconnected ends the place");
log.Read(Fabric("Connecting to mc.example.net, 25570"), start.AddSeconds(100));
log.Read("[16:58:10] [Server Connector #1/ERROR]: Couldn't connect to server", start.AddSeconds(101));
Check(log.Place == menu, "a failed connection ends the place");

log.Read("[16:59:00] [Server thread/INFO]: Starting integrated minecraft server version 1.21.1", start.AddSeconds(110));
Check(log.Place == new MinecraftPlace(PlaceKind.Singleplayer), "an integrated server is singleplayer");
log.Read(Fabric("Creating pipeline for dimension minecraft:the_nether"), start.AddSeconds(111));
Check(log.Place.Dimension == "minecraft:the_nether", "a pipeline made in a world names its dimension");
log.Read("[17:10:00] [Server thread/INFO]: Stopping singleplayer server as player logged out", start.AddSeconds(200));
Check(log.Place == menu, "leaving singleplayer ends the place");

foreach (var fake in new[]
         {
             Fabric("[CHAT] <Steve> Connecting to evil.example, 25565"),
             Fabric("[System] [CHAT] Starting integrated minecraft server version 1"),
             Forge("net.minecraft.client.gui.components.ChatComponent", "[CHAT] Connecting to evil.example, 25565"),
             "Connecting to evil.example, 25565",
             Fabric("Connecting to evil.example, 99999999999")
         })
{
    log.Read(fake, start.AddSeconds(210));
    Check(log.Place == menu, $"not a real line: {fake}");
}

log.Read(Fabric("Connecting to mc.example.net, 25570"), start.AddSeconds(220));
log.Read(Fabric("Creating pipeline for dimension §cnot an id"), start.AddSeconds(221));
Check(log.Place.Dimension is null, "only real dimension ids are used");

var midnight = new MinecraftLog("unused");
midnight.Read(Fabric("Reloading pipeline on dimension change: minecraft:overworld => minecraft:the_nether"), start);
midnight.Read(Fabric("Started 10 worker threads"), start);
Check(midnight.Place == new MinecraftPlace(PlaceKind.World, Dimension: "minecraft:the_nether"), "a log that starts mid-game still shows you are in a world");

var about = new MinecraftLog("unused");
about.Read(Forge("net.neoforged.neoforge.common.NeoForgeMod/NEOFORGE-MOD", "NeoForge mod loading, version 21.1.267, for MC 1.21.1"), start);
Check(about is { Game: "Minecraft 1.21.1 (NeoForge)", Player: null }, "NeoForge names the game version");
about.Read("[20:11:28] [modloading-worker-0/INFO] [ne.mi.co.ForgeMod/FORGEMOD]: Forge mod loading, version 47.4.0, for MC 1.20.1 with MCP 20230612.114412", start);
Check(about.Game == "Minecraft 1.20.1 (Forge)", "Forge names the game version");
about.Read("[16:52:04] [main/INFO]: Loading Minecraft 26.1.2 with Fabric Loader 0.19.5", start);
Check(about.Game == "Minecraft 26.1.2 (Fabric)", "Fabric names the game version");
about.Read(Fabric("[CHAT] Alex_99 has made the advancement [Stone Age]"), start);
Check(about.Player is null, "an advancement before the name is known is ignored");
about.Read(Forge("net.minecraft.client.Minecraft", "Setting user: Alex_99"), start);
Check(about.Player == new MinecraftPlayer("Alex_99"), "the log names the player");
about.Read(Fabric("[CHAT] Alex_99 has made the advancement [Ashes 'n Bones]"), start);
Check(about.Player == new MinecraftPlayer("Alex_99", "Ashes 'n Bones"), "your advancement is followed");
about.Read(Fabric("[CHAT] Steve has made the advancement [Stone Age]"), start);
about.Read(Fabric("[CHAT] <Steve> Alex_99 has made the advancement [Fake]"), start);
about.Read(Fabric("[CHAT] Alex_99: Alex_99 has made the advancement [Fake]"), start);
Check(about.Player?.Advancement == "Ashes 'n Bones", "other players' advancements and chat don't count");
about.Read(Fabric("[CHAT] Alex_99 has completed the challenge [Adventuring Time]"), start);
Check(about.Player?.Advancement == "Adventuring Time", "a challenge counts");
about.Read(Fabric("[CHAT] Alex_99 has reached the goal [Sky's the Limit]"), start);
Check(about.Player?.Advancement == "Sky's the Limit", "a goal counts");
about.Read(Fabric("Setting user: ../evil?x=1"), start);
Check(about.Player?.Name == "Alex_99", "a name Minecraft wouldn't allow is ignored");

Check(MinecraftServer.ParsePlayers("""{"version":{"name":"1.21.1"},"players":{"online":2,"max":20,"sample":[{"name":"Steve"}]}}""") == new PresenceParty(2, 20), "the player count is read");
Check(MinecraftServer.ParsePlayers("""{"players":{"online":25,"max":20}}""") == new PresenceParty(25, 25), "more players than slots still counts");
Check(new[] { """{"players":{"online":0,"max":20}}""", """{"players":{"online":-1,"max":20}}""", """{"players":{"online":"2","max":20}}""", """{"players":{"online":99999999999,"max":1}}""",
        """{"players":null}""", "{}", "[]", "hello", "" }.All(json => MinecraftServer.ParsePlayers(json) is null), "an odd answer has no player count");

var status = "{\"players\":{\"online\":3,\"max\":50},\"favicon\":\"" + new string('a', 20000) + "\"}";
var asked = await Serve(Packet([0, .. VarInt(status.Length), .. Encoding.UTF8.GetBytes(status)]));
Check(asked.Players == new PresenceParty(3, 50), "a server's status is asked for and read");
Check(asked.Request.AsSpan().IndexOf("127.0.0.1"u8) == 8 && asked.Request[^3..] is [1, 1, 0], "the request is a status request for that server, not a login");
Check((await Serve([])).Players is null, "a server that hangs up has no player count");
Check((await Serve(VarInt(int.MaxValue))).Players is null, "an answer that claims to be huge is refused");
Check((await Serve(Packet([0, .. VarInt(500), 1, 2]))).Players is null, "an answer that is cut short is refused");
Check((await Serve([255, 255, 255, 255, 255, 255, 255])).Players is null, "an answer with a broken length is refused");

var silent = new TcpListener(IPAddress.Loopback, 0);
silent.Start();
var waited = System.Diagnostics.Stopwatch.StartNew();
Check(await MinecraftServer.PlayersAsync("127.0.0.1", ((IPEndPoint)silent.LocalEndpoint).Port, default) is null && waited.Elapsed < TimeSpan.FromSeconds(4), "a server that never answers is given up on");
silent.Stop();

var folder = Directory.CreateTempSubdirectory("aura-minecraft-").FullName;

try
{
    var file = Path.Combine(folder, "latest.log");
    File.WriteAllText(file, Fabric("Connecting to one.example, 1") + "\r\n" + Fabric("Creating pipeline for dimension minecraft:the_"));
    var tail = new MinecraftLog(file);
    tail.Update(start);
    Check(tail.Place == new MinecraftPlace(PlaceKind.Server, "one.example", 1), "a half-written line waits for the rest");

    using (var writer = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
    {
        writer.Write("nether\r\n"u8);
        writer.Flush();
        tail.Update(start);
        Check(tail.Place.Dimension == "minecraft:the_nether", "the rest of the line arrives while the game still writes");
    }

    File.WriteAllText(file, Fabric("new day") + "\n");
    tail.Update(start.AddSeconds(5));
    Check(tail.Place is { Host: "one.example", Dimension: "minecraft:the_nether" }, "the log starting over at midnight keeps the place");
    File.AppendAllText(file, Fabric("Creating pipeline for dimension minecraft:the_end") + "\n");
    tail.Update(start.AddSeconds(6));
    Check(tail.Place.Dimension == "minecraft:the_end", "the new day's log is read");

    File.AppendAllText(file, Fabric("Stopping worker threads") + "\n");
    tail.Update(start.AddSeconds(10));
    tail.Update(start.AddSeconds(25));
    Check(tail.Place == menu, "leaving is noticed even when nothing more is written");
    var started = DateTime.UtcNow.AddMinutes(-5);
    var launcher = Path.Combine(folder, "launcher", "instances");
    var running = Game(Path.Combine(launcher, "my pack", "minecraft"), started.AddMinutes(2));
    var older = Game(Path.Combine(launcher, "other", ".minecraft"), started.AddMinutes(1));
    var stale = Game(Path.Combine(folder, ".minecraft"), started.AddDays(-1));
    string[] roots = [launcher, stale, Path.Combine(folder, "missing")];
    Check(MinecraftInstance.Find(roots, started)?.GameFolder == running, "the instance is the one whose log is written last");
    File.SetLastWriteTimeUtc(Path.Combine(older, "logs", "latest.log"), started.AddMinutes(3));
    Check(MinecraftInstance.Find(roots, started)?.GameFolder == older, "both folder names launchers use are found");
    Check(MinecraftInstance.Find(roots, started.AddMinutes(4)) is null, "a log from before the game started isn't its log");
    Check(MinecraftInstance.Find([stale], started.AddDays(-2))?.GameFolder == stale, "a game folder given directly works too");

    var instance = new MinecraftInstance(running);
    Check(instance.Pack() == new MinecraftPack("Minecraft"), "without pack details it is plain Minecraft");
    File.WriteAllText(Path.Combine(launcher, "my pack", "instance.cfg"),
        "InstanceType=OneSix\nManagedPack=true\nManagedPackID=\nManagedPackName=All the Mods 10\nManagedPackType=flame\nManagedPackVersionName=8.7\nname=my instance\n");
    Check(instance.Pack() == new MinecraftPack("All the Mods 10", "8.7"), "the pack's name and version, not the name you gave the instance");
    Directory.CreateDirectory(Path.Combine(running, "config"));
    File.WriteAllText(Path.Combine(running, "config", "bcc-common.toml"), "[general]\n\t# Default: 0\n\tmodpackProjectID = 925200\n");
    Check(instance.Pack() == new MinecraftPack("All the Mods 10", "8.7", CurseForgeId: "925200"), "the CurseForge id comes from the pack's own config");
    File.WriteAllText(Path.Combine(launcher, "my pack", "instance.cfg"),
        "[General]\nManagedPack=true\nManagedPackID=KmiWHzQ4\nManagedPackName=\"Skyblocker, Modpack\"\nManagedPackType=modrinth\nManagedPackVersionName=3.5.8\n");
    Check(instance.Pack() == new MinecraftPack("Skyblocker, Modpack", "3.5.8", "KmiWHzQ4", "925200"), "Modrinth packs have their id in the launcher's file");
    File.WriteAllText(Path.Combine(launcher, "my pack", "instance.cfg"), "ManagedPack=false\nManagedPackName=\nname=secret plans\n");
    Check(instance.Pack().Name == "Minecraft", "an instance you made yourself keeps its name to itself");
    Check(new MinecraftInstance(Path.Combine(folder, "curseforge", "minecraft", "Instances", "Better MC")).Pack().Name == "Better MC" &&
          new MinecraftInstance(Path.Combine(folder, "ModrinthApp", "profiles", "Fabulously Optimized")).Pack().Name == "Fabulously Optimized",
        "CurseForge and Modrinth name the folder after the pack");

    Check(instance.ServerName("mc.example.net", 25565) is null, "no saved servers, no name");
    var servers = Path.Combine(running, "servers.dat");
    File.WriteAllBytes(servers, Servers(("Friends §aSMP", "mc.example.net"), ("Second", "MC.example.net:25570"), ("play.hub.example", "hub.example"),
        ("10.0.0.7", "lan"), ("ATM10 v8.7", "atm.example")));
    Check(instance.ServerName("mc.example.net", 25565) == "Friends SMP", "the saved name, without colour codes");
    Check(instance.ServerName("mc.example.net", 25570) == "Second", "a saved port picks the right entry");
    Check(instance.ServerName("mc.example.net", 25571) is null && instance.ServerName("elsewhere.example", 25565) is null, "unknown servers have no name");
    Check(instance.ServerName("hub.example", 25565) is null && instance.ServerName("lan", 25565) is null, "a name that is an address is never shown");
    Check(instance.ServerName("atm.example", 25565) == "ATM10 v8.7", "a version number isn't an address");
    File.WriteAllBytes(servers, Servers(("Friends", "mc.example.net"))[..40]);
    Check(instance.ServerName("mc.example.net", 25565) is null, "a broken file has no name");
    File.WriteAllBytes(servers, [10, 0, 0, 9, 0, 0, 0, 127, 255, 255, 255]);
    Check(instance.ServerName("mc.example.net", 25565) is null, "an impossible list doesn't hang");

    Check(instance.OwnCard() is null, "a pack without a card of its own");
    var config = Path.Combine(running, "config");
    var mods = Directory.CreateDirectory(Path.Combine(running, "mods")).FullName;
    var tweaks = Path.Combine(mods, "allthetweaks-1.21.1-2.12.1.jar");
    File.WriteAllText(Path.Combine(config, "allthetweaks-client.toml"), "#Enable Discord Rich Presence for this player\r\nrpc_enabled = true\r\n");
    Check(instance.OwnCard() is null, "settings left behind by a removed mod don't count");
    File.WriteAllText(tweaks, "");
    Check(instance.OwnCard()?.Contains("Mods → AllTheTweaks → Config") == true, "All the Mods packs say where to turn their card off");
    File.WriteAllText(Path.Combine(config, "allthetweaks-common.toml"), "[discord]\n\t#Enable Discord Rich Presence\n\tdiscord = false\n");
    Check(instance.OwnCard() is null, "a card the pack turned off for everyone");
    File.WriteAllText(Path.Combine(config, "allthetweaks-common.toml"), "[discord]\n\tdiscord = true\n");
    File.WriteAllText(Path.Combine(config, "allthetweaks-client.toml"), "rpc_enabled = false\n");
    Check(instance.OwnCard() is null, "the hint goes away once the card is off");
    File.Delete(Path.Combine(config, "allthetweaks-client.toml"));
    Check(instance.OwnCard()?.Contains("allthetweaks-common.toml") == true, "older All the Mods packs only have the file");
    File.Delete(tweaks);

    File.WriteAllText(Path.Combine(mods, "SimpleDiscordRichPresence-fabric-88.0.1-build.54+mc1.21.1.jar"), "");
    File.WriteAllText(Path.Combine(config, "sdrp-common.json5"), "{\n\t// set this to false.\n\t\"enabled\": true,\n\t\"logState\": false\n}");
    Check(instance.OwnCard()?.Contains("sdrp-common.json5") == true, "Simple Discord Rich Presence is recognised");
    File.WriteAllText(Path.Combine(config, "sdrp-common.json5"), "{\n\t\"enabled\": false,\n\t\"screens\": {\n\t\t\"enabled\": true\n\t}\n}");
    Check(instance.OwnCard() is null, "only its main switch counts");
    File.WriteAllText(Path.Combine(mods, "rpc-1.2.7+26.1-26.2.jar"), "");
    Check(instance.OwnCard() is null, "a mod that only sounds like it is left alone");

    Check(!instance.UseScript(true) && !Directory.Exists(Path.Combine(running, "kubejs")), "a pack without KubeJS gets no script");
    var scripts = Directory.CreateDirectory(Path.Combine(running, "kubejs", "client_scripts")).FullName;
    var script = Path.Combine(scripts, "aura_presence.js");
    File.WriteAllText(Path.Combine(scripts, "pack.js"), "theirs");
    Check(instance.UseScript(true) && File.ReadAllText(script).Contains("ClientEvents.tick"), "the script is added to a pack with KubeJS");
    File.WriteAllText(script, "old");
    Check(instance.UseScript(true) && File.ReadAllText(script).Contains("ClientEvents.tick"), "an older script is replaced");
    var written = File.GetLastWriteTimeUtc(script);
    Check(instance.UseScript(true) && File.GetLastWriteTimeUtc(script) == written, "a current script is left alone");

    Check(instance.Live(DateTime.UtcNow) is null, "no live details before the script runs");
    var details = Path.Combine(Directory.CreateDirectory(Path.Combine(running, "local")).FullName, "aura-presence.json");
    File.WriteAllText(details, """{"biome":"minecraft:dark_forest","item":"Netherite Pickaxe","quests":{"done":118,"total":4826}}""");
    Check(instance.Live(DateTime.UtcNow) == new MinecraftLive("minecraft:dark_forest", "Netherite Pickaxe", new QuestCount(118, 4826)), "live details are read");
    Check(instance.Live(DateTime.UtcNow.AddSeconds(40)) is null, "live details the game stopped writing are ignored");

    using (new FileStream(details, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        Check(instance.Live(DateTime.UtcNow) is not null, "live details are read while the game has the file open");

    Check(!instance.UseScript(false) && !File.Exists(script) && !File.Exists(details) && File.Exists(Path.Combine(scripts, "pack.js")), "turning it off removes only Aura's files");
}
finally
{
    Directory.Delete(folder, recursive: true);
}

var pack = new MinecraftPack("All the Mods 10", "8.7", CurseForgeId: "925200");
var all = new CardOptions { ServerName = true };
var overworld = new MinecraftPlace(PlaceKind.Server, "mc.example.net", 25565, "minecraft:overworld");
var packIcon = "https://media.forgecdn.net/avatars/thumbnails/1182/438/256/256/638755918649288941.png";

var inMenu = new MinecraftState(pack, menu, start) { Icon = packIcon };
var onServer = inMenu with { Place = overworld, ServerName = "Friends SMP" };
var alex = new MinecraftPlayer("Alex_99", "Stone Age");
var live = new MinecraftLive("minecraft:dark_forest", "Netherite Pickaxe", new QuestCount(118, 4826));

Check(MinecraftPlugin.Card(inMenu, all) is { Kind: ActivityKind.Playing, Name: "All the Mods 10", Details: "In the menu", State: null, Party: null, SmallImage: null, Buttons.Count: 0 } menuCard &&
      menuCard.StartedAt == start && menuCard.LargeImage == new PresenceImage(packIcon, "All the Mods 10 8.7"), "the menu card");
Check(MinecraftPlugin.Card(onServer with { ServerName = null }, all) is { Details: "Overworld", State: "On a server" }, "a server without a saved name");
Check(MinecraftPlugin.Card(onServer, all) is { Details: "Overworld", State: "Friends SMP" }, "a server with its saved name");
Check(MinecraftPlugin.Card(onServer, all with { ServerName = false }).State == "On a server", "the server name can be off");
Check(MinecraftPlugin.Card(inMenu with { Place = new MinecraftPlace(PlaceKind.Singleplayer, Dimension: "minecraft:the_nether"), Icon = null }, all) is
      { Details: "The Nether", State: "Singleplayer" } single && single.LargeImage?.Key == MinecraftPlugin.IconUrl, "singleplayer, with the Minecraft icon until the pack has one");
Check(MinecraftPlugin.Card(onServer with { Place = overworld with { Dimension = "twilightforest:twilight_forest" } }, all).Details == "Twilight Forest" &&
      MinecraftPlugin.Card(onServer with { Place = overworld with { Dimension = "mod:pockets/deep_dark" } }, all).Details == "Deep Dark", "modded dimensions are tidied");
Check(MinecraftPlugin.Card(onServer with { Place = overworld with { Dimension = null } }, all) is { Details: "Friends SMP", State: null } &&
      MinecraftPlugin.Card(onServer, all with { Dimension = false }) is { Details: "Friends SMP", State: null }, "with nothing for the first line the place moves up");
Check(MinecraftPlugin.Card(inMenu with { Place = new MinecraftPlace(PlaceKind.World, Dimension: "minecraft:the_end") }, all) is { Details: "The End", State: null } &&
      MinecraftPlugin.Card(inMenu with { Place = new MinecraftPlace(PlaceKind.World) }, all) is { Details: "In a world", State: null }, "a world without knowing which kind");
Check(MinecraftPlugin.Card(inMenu, all with { Timer = false }).StartedAt is null, "the time can be off");
Check(MinecraftPlugin.Card(new MinecraftState(new MinecraftPack("Minecraft"), menu, start), all).LargeImage == new PresenceImage(MinecraftPlugin.IconUrl, "Minecraft"), "plain Minecraft");
Check(MinecraftPlugin.Card(inMenu with { Game = "Minecraft 1.21.1 (NeoForge)" }, all).LargeImage?.Text == "All the Mods 10 8.7 - Minecraft 1.21.1 (NeoForge)" &&
      MinecraftPlugin.Card(new MinecraftState(new MinecraftPack("Minecraft"), menu, start) { Game = "Minecraft 1.21.1 (Fabric)" }, all).LargeImage?.Text == "Minecraft 1.21.1 (Fabric)", "the game version joins the pack's");

var counted = onServer with { Players = new PresenceParty(2, 20) };
Check(MinecraftPlugin.Card(counted, all) is { Details: "Overworld", State: "Friends SMP", Party: { Size: 2, Max: 20 } }, "the player count goes next to the server");
Check(MinecraftPlugin.Card(counted with { Place = overworld with { Dimension = null } }, all) is { Details: null, State: "Friends SMP", Party: not null }, "the player count stays next to the server without a first line");
Check(MinecraftPlugin.Card(counted, all with { Players = false }).Party is null && MinecraftPlugin.Card(counted with { Place = menu }, all).Party is null, "the player count can be off and is only for servers");

Check(MinecraftPlugin.Card(inMenu with { Player = alex }, all).SmallImage == new PresenceImage("https://mc-heads.net/avatar/Alex_99/128", "Alex_99"), "your skin, with only your name on hover");
Check(MinecraftPlugin.Card(inMenu with { Player = alex }, all with { Skin = false }).SmallImage is null, "the skin can be off");

string?[] Turns(MinecraftState state, CardOptions show) => [.. Enumerable.Range(0, 5).Select(turn => MinecraftPlugin.Card(state, show, turn).Details)];
var full = onServer with { Player = alex, Live = live };
Check(Turns(full, all).SequenceEqual(["Overworld - Dark Forest", "Quests: 118 of 4826", "Latest advancement: Stone Age", "Holding: Netherite Pickaxe", "Overworld - Dark Forest"]), "the first line takes turns");
Check(Turns(full, all with { Advancement = false, HeldItem = false }).SequenceEqual(["Overworld - Dark Forest", "Quests: 118 of 4826", "Overworld - Dark Forest", "Quests: 118 of 4826", "Overworld - Dark Forest"]), "facts that are off take no turn");
Check(Turns(full, all with { Skin = false, Quests = false, HeldItem = false, Biome = false }).Distinct().SequenceEqual(["Overworld", "Latest advancement: Stone Age"]), "the advancement doesn't need the skin");
Check(Turns(full with { Live = live with { HeldItem = null } }, all).SequenceEqual(["Overworld - Dark Forest", "Quests: 118 of 4826", "Latest advancement: Stone Age", "Overworld - Dark Forest", "Overworld - Dark Forest"]), "an empty hand doesn't move the other turns");
Check(Turns(full, all with { Dimension = false }).First() == "Dark Forest", "the biome can stand alone");
Check(Turns(onServer, all).Distinct().SequenceEqual(["Overworld"]) && Turns(full with { Place = menu }, all).Distinct().SequenceEqual(["In the menu"]), "nothing to take turns with, and none in the menu");
Check(Turns(full with { Live = new MinecraftLive(null, null, new QuestCount(0, 4826)) }, all with { Advancement = false }).Contains("Quests: 0 of 4826"), "no finished quests yet");

var linked = full with { Buttons = [new PresenceButton("View Modpack", new Uri("https://www.curseforge.com/minecraft/modpacks/all-the-mods-10"))] };
Check(MinecraftPlugin.Card(linked, all).Buttons.Single().Label == "View Modpack" && MinecraftPlugin.Card(linked, all with { Button = false }).Buttons.Count == 0, "the modpack button can be off");
Check(MinecraftPlugin.Card(linked, all) == MinecraftPlugin.Card(linked, all), "an unchanged card isn't sent again");
Check(MinecraftPlugin.IconUrl is { Length: > 0 and <= 256 }, "the icon URL fits Aura's limit");

Check(MinecraftLive.Parse("""{"biome":"atm:mining/deep","item":"","quests":null}""") == new MinecraftLive("atm:mining/deep", null, null), "missing details are left out");
Check(MinecraftLive.Parse("""{"biome":"not a biome","item":5,"quests":{"done":7,"total":3}}""") == new MinecraftLive(null, null, null), "odd details are left out");
Check(MinecraftLive.Parse("""{"quests":{"done":1.5,"total":"x"},"item":"  Sword\n "}""") == new MinecraftLive(null, "Sword", null), "item names are trimmed");
Check(MinecraftLive.Parse("""{"quests":{"done":118.0,"total":4826.0}}""")?.Quests == new QuestCount(118, 4826), "numbers written the JavaScript way are read");
Check(new[] { "", "{", "[]", "null", "7" }.All(json => MinecraftLive.Parse(json) is null), "a half-written file has no details");

Check(MinecraftPlugin.ParseUrl($$"""{"title":"ATM10","thumbnail":"{{packIcon}}"}""", "thumbnail") == packIcon, "the pack's icon is read");
Check(MinecraftPlugin.ParseUrl("""{"urls":{"curseforge":"https://www.curseforge.com/minecraft/modpacks/x"}}""", "urls", "curseforge") == "https://www.curseforge.com/minecraft/modpacks/x", "the pack's page is read");
Check(MinecraftPlugin.ParseUrl("""{"icon_url":null}""", "icon_url") is null && MinecraftPlugin.ParseUrl("{}", "icon_url") is null && MinecraftPlugin.ParseUrl("""{"urls":"x"}""", "urls", "curseforge") is null &&
      MinecraftPlugin.ParseUrl("<html>", "icon_url") is null && MinecraftPlugin.ParseUrl("[]", "icon_url") is null && MinecraftPlugin.ParseUrl(null, "icon_url") is null,
    "no address in an odd answer");
Check(MinecraftPlugin.ParseUrl("""{"icon_url":"http://cdn.example/a.png"}""", "icon_url") is null &&
      MinecraftPlugin.ParseUrl($$"""{"icon_url":"https://cdn.example/{{new string('a', 250)}}"}""", "icon_url") is null, "only https addresses that fit are used");

Console.WriteLine("All Minecraft checks passed.");

static async Task<(PresenceParty? Players, byte[] Request)> Serve(byte[] answer)
{
    using var server = new TcpListener(IPAddress.Loopback, 0);
    server.Start();
    var asking = MinecraftServer.PlayersAsync("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, default);
    using var client = await server.AcceptTcpClientAsync();
    var stream = client.GetStream();
    var request = new byte[64];
    var length = 0;

    while (length < 22)
        length += await stream.ReadAsync(request.AsMemory(length));

    foreach (var piece in answer.Chunk(5000))
    {
        await stream.WriteAsync(piece);
        await Task.Delay(20);
    }

    client.Client.Shutdown(SocketShutdown.Send);

    return (await asking, request[..length]);
}

static byte[] Packet(byte[] body) => [.. VarInt(body.Length), .. body];

static byte[] VarInt(int value)
{
    var bytes = new List<byte>();

    for (var rest = (uint)value; ; rest >>= 7)
    {
        if (rest < 128)
            return [.. bytes, (byte)rest];

        bytes.Add((byte)(rest | 128));
    }
}

static string Game(string folder, DateTime written)
{
    var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "logs")).FullName, "latest.log");
    File.WriteAllText(file, "");
    File.SetLastWriteTimeUtc(file, written);

    return folder;
}

static byte[] Servers(params (string Name, string Address)[] entries)
{
    using var bytes = new MemoryStream();

    void Text(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        bytes.Write([(byte)(utf8.Length >> 8), (byte)utf8.Length, .. utf8]);
    }

    bytes.WriteByte(10);
    Text("");
    bytes.WriteByte(9);
    Text("servers");
    bytes.Write([10, 0, 0, 0, (byte)entries.Length]);

    foreach (var (name, address) in entries)
    {
        bytes.WriteByte(1);
        Text("hidden");
        bytes.WriteByte(0);
        bytes.WriteByte(8);
        Text("ip");
        Text(address);
        bytes.WriteByte(8);
        Text("name");
        Text(name);
        bytes.WriteByte(0);
    }

    bytes.WriteByte(0);

    return bytes.ToArray();
}

static void Check(bool condition, string what)
{
    if (condition)
        return;

    Console.Error.WriteLine($"FAILED: {what}");
    Environment.Exit(1);
}
