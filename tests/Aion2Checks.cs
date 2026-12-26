#:property TargetFramework=net10.0
#:project ../plugins/Aura.Presence.Aion2/Aura.Presence.Aion2.csproj
#:project ../../AuraPresence/src/Aura.Presence.Sdk/Aura.Presence.Sdk.csproj

using Aura.Presence.Aion2;
using Aura.Presence.Sdk;

string[] log =
[
    "[2026-10-25T09:37:32.162+0100] [3] NC Crash Reporter is initialized.(1.0.49)",
    "[2026-10-25T09:37:46.144+0100] [0] Flow.PrePatch.Title",
    "[2026-10-25T09:46:06.300+0100] [0] Flow.LoginToLoginServer.Logined"
];
Check(Aion2Log.Read(log) == new Aion2Place(Aion2Phase.Starting, null, DateTimeOffset.Parse("2026-10-25T09:37:46.144+01:00")),
    "the title screen counts from its first line, and logging in doesn't restart it");

log = [.. log, "[2026-10-25T09:46:10.983+0100] [0] Flow.MoveToLobbyFromLogined.Lobby"];
Check(Aion2Log.Read(log) is { Phase: Aion2Phase.Lobby, MapId: null }, "character select");

log =
[
    .. log,
    "[2026-10-25T09:46:33.349+0100] [0] Flow.SelectCharacterInLobby.LoadComplete.Map(1010)",
    "[2026-10-25T09:46:36.415+0100] [0] Flow.SelectCharacterInLobby.Ingame",
    "[2026-10-25T09:47:25.164+0100] [0] Flow.Teleport.LoadComplete.Map(1010)",
    "[2026-10-25T09:50:18.671+0100] [0] Flow.Teleport.Streaming.Start (OnWaitingObjectsAllReady)",
    "[2026-10-25T09:50:22.395+0100] [0] Flow.Teleport.Ingame",
    "[2026-10-25T09:51:00.000+0100] [0] HUD.PartyDungeon.Open"
];
Check(Aion2Log.Read(log) == new Aion2Place(Aion2Phase.InGame, 1010, DateTimeOffset.Parse("2026-10-25T09:46:33.349+01:00")),
    "a teleport on the same map keeps the timer");

log =
[
    .. log,
    "[2026-10-25T09:52:29.67+0100] [0] Flow.Teleport.LoadComplete.Map(310055)",
    "[2026-10-25T09:52:54.46+0100] [0] Dungeon.Laborers Training Ground.Clear"
];
Check(Aion2Log.Read(log) == new Aion2Place(Aion2Phase.InGame, 310055, DateTimeOffset.Parse("2026-10-25T09:52:29.67+01:00")),
    "a new map restarts the timer, and short fractions parse");
Check(Aion2Log.Read([.. log, "[2026-10-25T10:00:00.000+0100] [0] Flow.Reconnect.Ingame"]) is { MapId: 310055 },
    "getting back in without a map keeps the last one");
Check(Aion2Log.Read(["garbage", "[not a time] [0] Flow.Teleport.LoadComplete.Map(20)", "[2026-10-25T09:00:00.000+0100] [0] Flow.Teleport.Ingame"]) is null,
    "lines that don't parse, or getting in before any map, read as nothing");

Check(Aion2Log.Where(20) == "In the Abyss" && Aion2Log.Where(50) == "At Home" && Aion2Log.Where(310049) == "In a Dungeon" && Aion2Log.Where(152005) == "In a Dungeon" &&
      Aion2Log.Where(142002) == "In a Dungeon" && Aion2Log.Where(503001) == "In the Abyss" && Aion2Log.Where(23) == "In the Abyss" &&
      Aion2Log.Where(60) == "In the Arena" && Aion2Log.Where(200003) == "In Nightmare" && Aion2Log.Where(200005) == "On a Quest" &&
      Aion2Log.Where(101001) == "On a Quest" && Aion2Log.Where(840032) == "On a Quest" && Aion2Log.Where(900002) == "In Odylium Repository" && Aion2Log.Where(900001) == "In the Unknown Fissure" &&
      Aion2Log.Where(910043) == "In Depository of Fates" && Aion2Log.Where(910013) == "In an Ascension Trial" && Aion2Log.Where(1110) == "Exploring Atreia" &&
      Aion2Log.Where(500037) == "Shugo Festival: Jump Jump" && Aion2Log.Where(500030) == "Shugo Festival: Nyerk Shooter" &&
      Aion2Log.Where(500033) == "Dimensional Invasion: Incursion of the Spirits" && Aion2Log.Where(500031) == "In a Dimensional Invasion" && Aion2Log.Where(500032) == "In a Dimensional Invasion" && Aion2Log.Where(500039) == "At the Shugo Festival" && Aion2Log.Where(600012) == "In Urugugu Canyon" && Aion2Log.Where(600092) == "In Ferocious Horn Den" &&
      Aion2Log.Where(600002) == "In Krao Cave" && Aion2Log.Where(600055) == "In a Transcendence Dungeon" && Aion2Log.Where(600065) == "In a Transcendence Dungeon" && Aion2Log.Where(600102) == "In a Party Dungeon" && Aion2Log.Where(504013) == "In the Abyss" &&
      Aion2Log.Where(1010) == "Exploring Atreia" && Aion2Log.Where(null) == "Exploring Atreia", "map kinds");

var dungeons = new Dictionary<int, string>();
Aion2Log.LearnDungeons(
[
    "[2026-10-25T09:46:33.349+0100] [0] Flow.SelectCharacterInLobby.LoadComplete.Map(1010)",
    "[2026-10-25T09:47:00.000+0100] [0] Dungeon.Cohta Outpost.Clear",
    "[2026-10-25T09:50:57.902+0100] [0] Flow.Teleport.LoadComplete.Map(310049)",
    "[2026-10-25T09:51:53.992+0100] [0] Dungeon.Dratona Outpost.Clear",
    "[2026-10-25T09:52:29.67+0100] [0] Flow.Teleport.LoadComplete.Map(310015)",
    "[2026-10-25T09:52:54.46+0100] [0] Dungeon.Kius' Residence.Clear",
    "[2026-10-25T09:53:00.000+0100] [0] Flow.Teleport.LoadComplete.Map(600053)",
    "[2026-10-25T09:54:00.000+0100] [0] Dungeon.Party.None.Clear"
], dungeons);
Check(dungeons.Count == 2 && dungeons[310049] == "Dratona Outpost" && dungeons[310015] == "Kius' Residence",
    "dungeon names are learned from clears on dungeon maps only");
Check(Aion2Log.Where(310049, dungeons) == "In Dratona Outpost" && Aion2Log.Where(310050, dungeons) == "In a Dungeon" &&
      Aion2Log.Where(1010, dungeons) == "Exploring Atreia", "a learned name replaces the kind of place");

var folder = Directory.CreateTempSubdirectory("aura-aion2-checks");
var old = Path.Combine(folder.FullName, "OLD.breadcrumb.log");
var current = Path.Combine(folder.FullName, "NEW.breadcrumb.log");
File.WriteAllText(old, "");
File.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-2));
File.WriteAllText(current, "[2026-10-25T09:37:46.144+0100] [0] Flow.PrePatch.Title\r\n");
File.WriteAllText(Path.Combine(folder.FullName, "NEW.execution.json"), "{}");
Check(Aion2Log.Newest(folder.FullName, DateTime.UtcNow.AddHours(-1)) == current, "the log of the running game is the newest one created since it started");
Check(Aion2Log.Newest(folder.FullName, DateTime.UtcNow.AddHours(1)) is null, "a log from before the game started isn't used");
Check(Aion2Log.Read(Aion2Log.ReadLines(current)) is { Phase: Aion2Phase.Starting }, "CRLF lines are read");

var portraits = Path.Combine(folder.FullName, "Saved_Steam", "PersistentDownloadDir", "ProfileImages");
Directory.CreateDirectory(portraits);
File.WriteAllText(Path.Combine(portraits, "1301_366198944000000001_3480_639263849274240000.png"), "");
Check(Aion2Site.CachedPortraits(folder.FullName).SetEquals(["1301_366198944000000001"]), "cached portraits give server and character key");
Check(Aion2Site.CachedPortraits(Path.Combine(folder.FullName, "missing")).Count == 0, "no game folder, no portraits");
folder.Delete(true);

const string Search = """
    {"list":[
      {"characterId":"AAAAAAAA_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA1%3D","name":"<strong>MoraL</strong>","race":1,"pcId":34,"level":45,"serverId":1301,"serverName":"Siel","profileImageUrl":"/game_profile_images/aion2global/images?gameServerKey=1301&charKey=366198944000000001","region":"eu"},
      {"characterId":"AAAAAAAA-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA2%3D","name":"<strong>Moral</strong>a","serverId":1301,"region":"eu"},
      {"characterId":"AAAAAAAA_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA3%3D","name":"<strong>Moral</strong>","serverId":2318,"profileImageUrl":"/game_profile_images/aion2global/images?gameServerKey=2318&charKey=652458996000000002","region":"eu"},
      {"name":"no id"}
    ],"pagination":{"page":1}}
    """;
var found = Aion2Site.ParseSearch(Search);
Check(found.Count == 3 && found[0] == new Aion2Match("AAAAAAAA_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA1=", 1301, "eu", "MoraL", 34, "366198944000000001"),
    "search results lose their markup and URL encoding");
Check(Aion2Site.ParseSearch("not json").Count == 0 && Aion2Site.ParseSearch("""{"list":5}""").Count == 0, "a changed search format reads as nothing");

HashSet<string> none = [];
Check(Aion2Site.Pick("morala", found, null, none) == found[1], "one character with the name is picked, whatever the case");
Check(Aion2Site.Pick("Moral", found, null, none) is null, "two characters with the name and no portraits: none is guessed");
Check(Aion2Site.Pick("Moral", found, null, new HashSet<string> { "1301_366198944000000001" }) == found[0],
    "the character whose portrait the game saved wins");
Check(Aion2Site.Pick("Moral", found, null, new HashSet<string> { "2318_1" }) == found[2], "otherwise the one on a server the game saved portraits for");
Check(Aion2Site.Pick("Nobody", found, null, none) is null, "no match, no character");
Check(Aion2Site.Pick("morala", found, null, new HashSet<string> { "2318_652458996000000002" }) == found[1],
    "a single character with the name still wins when the known key is someone else's");

const string Info = """
    {"profile":{"characterId":"x","characterLevel":45,"characterName":"MoraL","className":"Chanter","serverId":1301,"serverName":"Siel"},"stat":{}}
    """;
var character = Aion2Site.ParseProfile(Info, found[0]);
Check(character == new Aion2Character("MoraL", 45, "Chanter", "Siel", found[0].Page), "the profile");
Check(found[0].Page.AbsoluteUri == "https://aion2.plaync.com/en-us/characters/1301/AAAAAAAA_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA1%3D?region=eu",
    "the character page link");
Check(Aion2Site.ParseProfile("""{"detail":"Resource not found","status":404}""", found[0]) is null &&
      Aion2Site.ParseProfile("<html>", found[0]) is null, "a missing profile reads as nothing");
Check(character!.ClassIconUrl == "https://assets.playnccdn.com/static-aion2/characters/img/class/class_icon_chanter.png" &&
      (character with { ClassName = "Spiritmaster" }).ClassIconUrl!.EndsWith("class_icon_elementalist.png") &&
      (character with { ClassName = "Brawler" }).ClassIconUrl!.EndsWith("class_icon_fighter.png") &&
      (character with { ClassName = "Painter" }).ClassIconUrl is null, "class icons, with the Spiritmaster's and Brawler's file names");

var since = DateTimeOffset.Parse("2026-10-25T09:52:29Z");
var inGame = new Aion2Place(Aion2Phase.InGame, 20, since);
var card = Aion2Plugin.Card(inGame, character, false);
Check(card is { Kind: ActivityKind.Playing, Name: "AION 2", Details: "MoraL - Level 45 Chanter", State: "In the Abyss" } && card.StartedAt == since &&
      card.LargeImage == new PresenceImage(Aion2Plugin.IconUrl, "AION 2") &&
      card.SmallImage == new PresenceImage(character.ClassIconUrl!, "Chanter - Siel") && card.Buttons.Count == 0, "the full card");
Check(Aion2Plugin.Card(inGame, null, true) is { Details: "In the Abyss", State: null, SmallImage: null, Buttons.Count: 0 }, "without a character");
Check(Aion2Plugin.Card(new Aion2Place(Aion2Phase.Lobby, null, since), character, true) is { Details: "Choosing a Character", State: null, SmallImage: null } lobby &&
      lobby.Buttons.Single() == new PresenceButton("Character Page", found[0].Page), "character select doesn't name the character, but keeps the button");
Check(Aion2Plugin.Card(new Aion2Place(Aion2Phase.Starting, null, since), null, false).Details == "Logging In", "starting up");
Check(Aion2Plugin.IconUrl.Length <= 256 && character.ClassIconUrl!.Length <= 256 && found[0].Page.AbsoluteUri.Length <= 512, "URLs fit Aura's limits");

Check(Aion2Site.Pick("Moral", found, new Aion2Self("Moral", 1301, 34, 45), none) == found[0] && Aion2Site.Pick("Moral", found, new Aion2Self("Moral", 1301, 46, 45), none) is null &&
      Aion2Site.Pick("Moral", found, new Aion2Self("Moral", 1302, 34, 45), none) is null,
    "a character found in the game's traffic must match its server and class, so two characters that swapped names aren't mixed up");

const long Kit = 366198944000000003, X = 366198944000000004, Other = 366198944000000005;
var list = Packet(0x3626, [.. Key(Kit), 0, 0, 0, 0, .. Key(X), 0, 0, 0, 0, .. Key(Other)]);
var selected = Packet(0x61a0, [1, 2, .. Key(X), 0, 0]);
var roster = Packet(0x8a05, [.. Key(Kit), 0x22, 0, 0, 0, 3, .. "Kit"u8, 0x2d, 0, 0, 0, .. Key(X), 0x1a, 0, 0, 0, 1, (byte)'X', 0x2d, 0, 0, 0]);
byte[] entered = [0x93, 0x18, 0xdf, 0x81, 0xc1, 0x28, 0x37, 4, .. "Mira"u8, 0x15, 0x05, 0x1a, 0, 0, 0, 1, 0x2d, 0, 0, 0, 0x50, .. Key(X)];
Check(Aion2Stream.Self(Packet(0x3633, entered)) == new Aion2Self("Mira", 1301, 26, 45), "entering the world gives name, server, class and level");
Check(Aion2Stream.Self(Packet(0x3633, [.. entered[..2], 0x5f, .. entered[3..]])) == new Aion2Self("Mira", 1301, 26, 45), "so does entering a festival game, where a flag is off");
Check(Aion2Stream.Self(Packet(0x3634, entered)) is null && Aion2Stream.Self(list) is null && Aion2Stream.Self(roster) is null, "other packets don't name you");
Check(Aion2Stream.Self(Packet(0x3633, [1, 1, 1, 1, 1, 1, 2, 0xff, 0xfe, .. new byte[11]])) is null &&
      Aion2Stream.Self(Packet(0x3633, [0x80, 0x80])) is null && Aion2Stream.Self(Packet(0x3633, [1, 1, 1, 1, 1, 1, 40, .. Key(X)])) is null, "broken or cut names are skipped");

string[] entries =
[
    "[2026-12-22T18:06:30.668+0100] [0] Flow.SelectCharacterInLobby.LoadComplete.Map(1010)",
    "[2026-12-22T18:19:40.998+0100] [0] Flow.ChangeCharacter.LoadComplete.Map(1010)",
    "[2026-12-22T18:19:50.509+0100] [0] Flow.ChangeCharacter.Ingame",
    "[2026-12-22T18:25:00.000+0100] [0] Flow.Teleport.LoadComplete.Map(20)"
];
Check(Aion2Log.Entered(entries) == DateTimeOffset.Parse("2026-12-22T17:19:40.998Z") && Aion2Log.Entered(entries[3..]) is null, "the last time a character entered the world");

var brawler = new Aion2Self("X", 1301, 46, 45);
Check(Aion2Plugin.Restored("7:8", Aion2Plugin.Saved("7:8", brawler, DateTimeOffset.UnixEpoch)) is { } back && back.Self == brawler && back.At == DateTimeOffset.UnixEpoch,
    "the character survives a restart of Aura");
Check(Aion2Plugin.Restored("7:9", Aion2Plugin.Saved("7:8", brawler, DateTimeOffset.UnixEpoch)) is null && Aion2Plugin.Restored("7:8", "") is null &&
      Aion2Plugin.Restored("7:8", "7:8:366198944000000004") is null, "but not a restart of the game");

Check(Aion2Stream.Frame(list) == (list.Length, 1) && Aion2Stream.Frame(list[..5]) == (0, 0) && Aion2Stream.Frame([0x01, 0x00, 0x00]).Size < 0,
    "frames: whole, still arriving, impossible");
Check(Aion2Stream.Lz4([0x40, .. "abcd"u8, 0x04, 0x00], 8) is { } plain && plain.SequenceEqual("abcdabcd"u8.ToArray()), "LZ4 literals and a match");
Check(Aion2Stream.Lz4([0x40, .. "abcd"u8, 0x09, 0x00], 8) is null && Aion2Stream.Lz4([0x40, .. "abcd"u8], 8) is null, "bad LZ4 is refused");

byte[] inner = [.. selected, .. roster];
var container = Packet(0xffff, [.. BitConverter.GetBytes(inner.Length), .. Literals(inner)]);
var stream = new Aion2Stream();
Check(stream.Feed(1000, list[3..]).Count == 0, "a stream joined mid-packet waits for a packet start");
Check(stream.Feed(1500, [.. list, .. container[..10]]).Count == 0, "a segment that ends mid-packet doesn't start the stream");
var decoded = stream.Feed(2000, list);
Check(decoded.Count == 1 && decoded[0].SequenceEqual(list), "it syncs on a segment of whole packets");
Check(stream.Feed(2000 + (uint)list.Length, container[..10]).Count == 0, "a packet still arriving waits");
decoded = stream.Feed(2000 + (uint)list.Length + 10, container[10..]);
Check(decoded.Count == 2 && decoded[0].SequenceEqual(selected) && decoded[1].SequenceEqual(roster), "containers are unpacked across segments");
Check(stream.Feed(2000, list).Count == 0, "a resent segment is dropped");
var next = 2000 + (uint)list.Length + (uint)container.Length;
Check(stream.Feed(next + (uint)list.Length, selected).Count == 0 && stream.Feed(next, list).Count == 2, "segments that arrive out of order are put back in order");
next += (uint)(list.Length + selected.Length);
Check(Enumerable.Range(0, 64).All(at => stream.Feed(next + 100 + (uint)at, selected[..1]).Count == 0) && stream.Feed(next + 1000, selected).Count == 1,
    "after a lost segment it syncs again");
next += 1000 + (uint)selected.Length;
Check(Enumerable.Range(1, 65).Sum(at => stream.Feed(next + (uint)(at * list.Length), list).Count) == 65, "nothing after a lost segment is thrown away");

var mira = new Aion2Self("Mira", 1301, 26, 45);
Check(Aion2Character.Playing(mira, null) == new Aion2Character("Mira", 45, "Sorcerer", "", null), "the game's own data is enough for a character");
Check(Aion2Character.Playing(mira, character) == new Aion2Character("Mira", 45, "Sorcerer", "Siel", found[0].Page) &&
      Aion2Character.Playing(mira with { Level = 44 }, character)!.Level == 45, "the site adds the server, the page and a newer level");
Check(Aion2Character.Playing(null, character) == character && Aion2Character.Playing(null, null) is null, "without the game's data, the site's is used");
Check(Enumerable.Range(5, 32).Append(48).Select(id => Aion2Character.Playing(mira with { ClassId = id }, null)!.ClassName).Distinct()
          .SequenceEqual(["Gladiator", "Templar", "Ranger", "Assassin", "Spiritmaster", "Sorcerer", "Cleric", "Chanter", "Brawler"]) &&
      new[] { 0, 4, 40, 99 }.All(id => Aion2Character.Playing(mira with { ClassId = id }, null)!.ClassName == ""), "class IDs, four per class");
Check(Aion2Plugin.Card(inGame, Aion2Character.Playing(mira with { ClassId = 99 }, null), true) is { Details: "Mira - Level 45", SmallImage: null, Buttons.Count: 0 },
    "a new class and a character the site doesn't know still get a card");

byte[] ethernet = [.. new byte[12], 0x08, 0x00, 0x45, 0, 0, 44, 0, 0, 0, 0, 64, 6, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8,
    0x1f, 0x90, 0xc6, 0x17, 0, 0, 0x03, 0xe8, 0, 0, 0, 0, 0x50, 0x18, 0, 0, 0, 0, 0, 0, .. "data"u8, 0, 0];
Check(Aion2Capture.Payload(ethernet, 1) is { SourcePort: 8080, DestinationPort: 50711, Sequence: 1000 } tcp && tcp.Payload.Span.SequenceEqual("data"u8),
    "TCP payload, ports and sequence from an Ethernet frame, without its padding");
Check(Aion2Capture.Load(Path.Combine(Path.GetTempPath(), "no-npcap.dll")) is null, "without Npcap there is nothing to load");
Check(Aion2Capture.Payload(ethernet[..20], 1) is null && Aion2Capture.Payload(ethernet, 147) is null, "short frames and unknown links are skipped");

var status = new Aion2Status();
var clock = since;
void Got(ushort opcode, params byte[] body) => status.Read(Packet(opcode, body), clock);
void Flight(int left) => Got(0x8d00, [0xe6, 0x1c, 1, 1, 6, .. BitConverter.GetBytes(left)]);
Got(0x8d21, 0xe6, 0x1c, 0, 1);
Check(status.Text(clock) is null, "a fight counts only once Aura knows which creature you are");
Flight(500000);
Check(status.Text(clock) == "In Combat", "your own fight");
Got(0x8d21, 0xe6, 0x1c, 0, 0);
Check(status.Text(clock += TimeSpan.FromSeconds(5)) == "In Combat" && status.Text(clock += TimeSpan.FromSeconds(6)) is null, "a fight ends after a short pause");
Got(0x8d21, 0xdd, 0x17, 0, 1);
Got(0x8d00, 0xdd, 0x17, 2, 1, 6, 1, 0, 0, 0);
Check(status.Text(clock) is null, "someone else's fight isn't yours");
Flight(499000);
Check(status.Text(clock) is null, "a short glide isn't flying");
clock += TimeSpan.FromSeconds(3);
Flight(470000);
Check(status.Text(clock) == "Flying", "flying uses up flight energy");
Flight(471000);
Check(status.Text(clock) is null, "landing refills it");
byte[] Member(int player) => [0x15, 0x05, 36, .. System.Text.Encoding.UTF8.GetBytes(new Guid(player, 0, 0, new byte[8]).ToString()), .. BitConverter.GetBytes((long)player)];
byte[] Group(long leader, int members) => [0, 1, 2, 3, 0, 4, 5, 6, 7, .. BitConverter.GetBytes(leader), 5, 0, 0, 0, .. Enumerable.Range(1, members).SelectMany(Member)];
Got(0x920d, Member(9));
Check(status.Party is null, "no party before you join one");
Got(0x9200, Group(1, 1));
Got(0x920d, Member(2));
Got(0x920d, Member(2));
Check(status.Party == new PresenceParty(2, 5) && status.Text(clock) is null, "each member counts once");
status.Entered("Mira");
Check(status.Party == new PresenceParty(2, 5), "the first teleport Aura sees keeps the party");
Got(0x9200, Group(1, 3));
status.Entered("Mira");
Check(status.Party == new PresenceParty(3, 5), "a teleport keeps the party");
Got(0x9200, Group(1, 6));
Check(status.Party == new PresenceParty(6, 20), "more than five is a force");
Got(0x9200, Group(0, 1));
Check(status.Party == new PresenceParty(1, 20), "a force has no party leader");
Got(0x920d, Member(2));
Check(status.Party == new PresenceParty(2, 20), "a force grows");
Got(0x921f, 3);
Check(status.Party is null, "a disbanded force disappears");
Got(0x9200, Group(1, 6));
Got(0x9211, BitConverter.GetBytes(6L));
Check(status.Party == new PresenceParty(6, 20), "a new leader still counts");
Got(0x9200, Group(1, 2));
Check(status.Party == new PresenceParty(2, 5), "a new member list replaces the old one");
status.Entered("X");
Got(0x921c, BitConverter.GetBytes(7L));
Got(0x921c, BitConverter.GetBytes(7L));
Check(status.Party == new PresenceParty(2, 5), "a member far away shows a party Aura missed");
Got(0x9213, 0);
Got(0x9200, Group(1, 1));
status.Entered("Mira");
Check(status.Party is null, "another character starts without a party");
Got(0x9200, Group(1, 5));
Got(0x9232, new byte[8]);
Got(0x9200, Group(1, 5));
status.Entered("Mira");
Check(status.Party == new PresenceParty(5, 5), "a party moves to another server with you");
Got(0x9232, new byte[8]);
status.Entered("Mira");
Check(status.Party is null, "a party that ended on the way to another server is gone");
Got(0x9200, Group(1, 1));
Got(0x9213, 0);
Got(0x8d21, 0x80);
Got(0x8d00, 0xe6, 0x1c, 1);
Got(0x9200, 36, 1, 2);
Check(status.Party is null && status.Text(clock) is null, "leaving the party, and cut packets are skipped");
Check(Aion2Plugin.Card(inGame, character, false, party: new PresenceParty(2, 5)) is { State: "In the Abyss - In Party", Party: { Size: 2, Max: 5 } } &&
      Aion2Plugin.Card(inGame, character, false, party: new PresenceParty(1, 20)).State == "In the Abyss - In Force" &&
      Aion2Plugin.Card(inGame, character, false, null, "In Combat", new PresenceParty(1, 20)) is { State: "In the Abyss - In Combat", Party.Max: 20 } &&
      Aion2Plugin.Card(new Aion2Place(Aion2Phase.Lobby, null, since), character, false, party: new PresenceParty(2, 5)) is { Details: "Choosing a Character", Party: null }, "parties and forces show only in game");
Check(Aion2Plugin.Card(inGame, character, false, null, "In Combat").State == "In the Abyss - In Combat", "the card shows what you're doing");

if (System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName(), System.Net.Sockets.AddressFamily.InterNetwork).FirstOrDefault(address => !System.Net.IPAddress.IsLoopback(address)) is { } own)
{
    using var listener = new System.Net.Sockets.TcpListener(own, 0);
    listener.Start();
    using var client = new System.Net.Sockets.TcpClient();
    client.Connect((System.Net.IPEndPoint)listener.LocalEndpoint);
    var port = ((System.Net.IPEndPoint)client.Client.RemoteEndPoint!).Port;
    Check(Aion2Capture.Connections(new HashSet<int> { 4, Environment.ProcessId }).Any(connection => connection.RemotePort == port) &&
          Aion2Capture.Connections(new HashSet<int> { 4 }).All(connection => connection.RemotePort != port), "connections of every process of the game are found");
}

Console.WriteLine("All AION 2 checks passed.");

static byte[] Key(long key) => BitConverter.GetBytes(key);

static byte[] Packet(ushort opcode, byte[] body) => [.. body.Length < 122 ? (byte[])[(byte)(body.Length + 6)] : [(byte)(body.Length + 6 | 0x80), (byte)(body.Length + 6 >> 7)], (byte)opcode, (byte)(opcode >> 8), .. body];

static byte[] Literals(byte[] data)
{
    var extra = data.Length - 15;
    var length = new List<byte>();

    for (; extra >= 255; extra -= 255)
        length.Add(255);

    return data.Length < 15 ? [(byte)(data.Length << 4), .. data] : [0xf0, .. length, (byte)extra, .. data];
}

static void Check(bool condition, string what)
{
    if (condition)
        return;

    Console.Error.WriteLine($"FAILED: {what}");
    Environment.Exit(1);
}
