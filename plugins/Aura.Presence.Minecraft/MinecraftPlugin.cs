using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Aura.Presence.Sdk;
using Process = System.Diagnostics.Process;

namespace Aura.Presence.Minecraft;

public sealed record CardOptions
{
    public bool Dimension { get; init; } = true;

    public bool ServerName { get; init; }

    public bool Players { get; init; } = true;

    public bool Skin { get; init; } = true;

    public bool Advancement { get; init; } = true;

    public bool Button { get; init; } = true;

    public bool Timer { get; init; } = true;

    public bool Biome { get; init; } = true;

    public bool Quests { get; init; } = true;

    public bool HeldItem { get; init; } = true;
}

public sealed record MinecraftState(MinecraftPack Pack, MinecraftPlace Place, DateTimeOffset StartedAt)
{
    public string? ServerName { get; init; }

    public PresenceParty? Players { get; init; }

    public MinecraftPlayer? Player { get; init; }

    public string? Game { get; init; }

    public string? Icon { get; init; }

    public IReadOnlyList<PresenceButton> Buttons { get; init; } = [];

    public MinecraftLive? Live { get; init; }
}

public sealed class MinecraftPlugin : IPresencePlugin
{
    public const string IconUrl = "https://cdn.discordapp.com/app-icons/1402418491272986635/166fbad351ecdd02d11a3b464748f66b.png?size=512";

    private const string DimensionSetting = "showDimension";
    private const string ServerNameSetting = "showServerName";
    private const string PlayersSetting = "showPlayers";
    private const string SkinSetting = "showSkin";
    private const string AdvancementSetting = "showAdvancement";
    private const string ButtonSetting = "showButton";
    private const string TimerSetting = "showTimer";
    private const string LiveSetting = "useScript";
    private const string BiomeSetting = "showBiome";
    private const string QuestsSetting = "showQuests";
    private const string HeldItemSetting = "showHeldItem";
    private const string FolderSetting = "instancesFolder";
    private const string ShownCard = "On your activity";
    private const string LiveCard = "Live details";
    private const string LauncherCard = "Your modpack";
    private const string OwnCardGuide = "https://github.com/Nyakaze/AuraPlugins/blob/main/plugins/Aura.Presence.Minecraft/README.md#turn-off-the-modpacks-own-card";
    private const string CurseForge = "https://www.curseforge.com/";
    private const int MaxUrl = 256;

    private static readonly string[] Processes = ["javaw", "java"];
    private static readonly string[] WindowClasses = ["GLFW30", "LWJGL"];
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FolderGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LiveGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan IconRetry = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PlayersInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private CardOptions _show = new();
    private bool _live;
    private string[] _folders = [];
    private (int ProcessId, DateTime StartedAt)? _game;
    private MinecraftInstance? _instance;
    private MinecraftLog? _log;
    private MinecraftPack _pack = new("Minecraft");
    private MinecraftPlace? _loggedPlace;
    private bool _scripted;
    private DateTimeOffset? _liveMissingSince;
    private string? _icon;
    private IReadOnlyList<PresenceButton> _buttons = [];
    private DateTimeOffset _iconTriedAt;
    private PresenceParty? _players;
    private (string Host, int Port)? _askedServer;
    private DateTimeOffset _askedAt;
    private PresenceActivity? _shown;

    public string Id => "minecraft";

    public string DisplayName => "Minecraft";

    public int DefaultPriority => 100;

    public string Description =>
        "Shows your Minecraft modpack, your dimension, your skin and whether you are in singleplayer or on a server, with its player count. Java Edition; nothing to set up.";

    public IReadOnlyList<PluginSetting> Settings =>
    [
        new ToggleSetting(DimensionSetting, "Dimension", true, "Such as \"The Nether\". Needs Iris, which most modpacks have.") { Card = ShownCard },
        new ToggleSetting(ServerNameSetting, "Server name", false,
            "The name you saved the server under, instead of \"On a server\". Its address is never shown.") { Card = ShownCard },
        new ToggleSetting(PlayersSetting, "Player count", true, "How many players are on the server. Aura asks the server, like Minecraft's server list does.") { Card = ShownCard },
        new ToggleSetting(SkinSetting, "Skin and name", true,
            "Your skin in the corner of the picture. Hovering over it shows your name.") { Card = ShownCard },
        new ToggleSetting(AdvancementSetting, "Latest advancement", true, "Your last one since you started the game. Needs Minecraft in English.") { Card = ShownCard },
        new ToggleSetting(ButtonSetting, "Modpack button", true, "Links to your modpack on CurseForge or Modrinth. Discord doesn't let you click it on your own profile.") { Card = ShownCard },
        new ToggleSetting(TimerSetting, "Time", true, "How long the game has been open.") { Card = ShownCard },
        new ToggleSetting(LiveSetting, "Use live details", false,
            "Only for modpacks with KubeJS, such as All the Mods. Aura adds one small script to the modpack's kubejs folder and removes it when you turn this off. Press F3+T in the game to load it.") { Card = LiveCard },
        new ToggleSetting(BiomeSetting, "Biome", true, "Such as \"Dark Forest\", next to the dimension.") { Card = LiveCard, ShowWhen = UsesLive },
        new ToggleSetting(QuestsSetting, "Quests", true, "How many quests your team has finished, for packs with FTB Quests.") { Card = LiveCard, ShowWhen = UsesLive },
        new ToggleSetting(HeldItemSetting, "Item in hand", true) { Card = LiveCard, ShowWhen = UsesLive },
        new LinkSetting("The modpack's own card", _ => new Uri(OwnCardGuide), "Show me how",
            "Many modpacks show a Discord card of their own, which can hide Aura's. In All the Mods, turn it off in the game under Mods → AllTheTweaks → Config.") { Card = LauncherCard },
        new TextSetting(FolderSetting, "Instances folder", "",
            "Only if your modpacks aren't in the usual folder of PolyMC, Prism Launcher, CurseForge, the Modrinth App or Minecraft's own launcher.") { Card = LauncherCard }
    ];

    public Task StartAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _context = context;
        _show = new CardOptions
        {
            Dimension = context.Settings.Get(DimensionSetting, true),
            ServerName = context.Settings.Get(ServerNameSetting, false),
            Players = context.Settings.Get(PlayersSetting, true),
            Skin = context.Settings.Get(SkinSetting, true),
            Advancement = context.Settings.Get(AdvancementSetting, true),
            Button = context.Settings.Get(ButtonSetting, true),
            Timer = context.Settings.Get(TimerSetting, true),
            Biome = context.Settings.Get(BiomeSetting, true),
            Quests = context.Settings.Get(QuestsSetting, true),
            HeldItem = context.Settings.Get(HeldItemSetting, true)
        };
        _live = UsesLive(context.Settings);
        _folders =
        [
            Path.Combine(appData, "PolyMC", "instances"),
            Path.Combine(appData, "PrismLauncher", "instances"),
            Path.Combine(profile, "curseforge", "minecraft", "Instances"),
            Path.Combine(appData, "ModrinthApp", "profiles"),
            Path.Combine(appData, ".minecraft"),
            .. context.Settings.Get(FolderSetting, "").Trim().Trim('"') is { Length: > 0 } folder ? new[] { folder } : []
        ];
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => RunAsync(_lifetime.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_lifetime is not null)
            await _lifetime.CancelAsync();

        if (_loop is not null)
            await _loop.WaitAsync(cancellationToken);

        _http.Dispose();
        _lifetime?.Dispose();
    }

    public static PresenceActivity Card(MinecraftState state, CardOptions show, int turn = 0)
    {
        var (pack, place) = (state.Pack, state.Place);
        var where = place.Kind switch
        {
            PlaceKind.Server => (show.ServerName ? state.ServerName : null) ?? "On a server",
            PlaceKind.Singleplayer => "Singleplayer",
            PlaceKind.World => "In a world",
            _ => "In the menu"
        };
        var facts = place.Kind == PlaceKind.Menu ? [] : Facts(state, show);
        var fact = facts.Select((_, skipped) => facts[(turn + skipped) % facts.Count]).FirstOrDefault(found => found is not null);
        var party = show.Players && place.Kind == PlaceKind.Server ? state.Players : null;
        var packLine = pack.Version is null ? pack.Name : $"{pack.Name} {pack.Version}";

        return new PresenceActivity
        {
            Kind = ActivityKind.Playing,
            Name = pack.Name,
            Details = fact ?? (party is null ? where : null),
            State = fact is null && party is null || place.Kind == PlaceKind.World ? null : where,
            LargeImage = new PresenceImage(state.Icon ?? IconUrl, state.Game is null ? packLine : packLine == "Minecraft" ? state.Game : $"{packLine} - {state.Game}"),
            SmallImage = show.Skin && state.Player is { } player ? new PresenceImage($"https://mc-heads.net/avatar/{player.Name}/128", player.Name) : null,
            Party = party,
            StartedAt = show.Timer ? state.StartedAt : null,
            Buttons = show.Button ? state.Buttons : []
        };
    }

    public static string? ParseUrl(string? json, params string[] path)
    {
        if (json is null)
            return null;

        try
        {
            using var document = JsonDocument.Parse(json);

            return path.Aggregate(document.RootElement, (element, key) => element.GetProperty(key)).GetString() is { Length: <= MaxUrl } url &&
                   url.StartsWith("https://", StringComparison.Ordinal)
                ? url
                : null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static List<string?> Facts(MinecraftState state, CardOptions show)
    {
        var dimension = show.Dimension && state.Place.Dimension is { } id ? TidyName(id) : null;
        var biome = show.Biome && state.Live?.Biome is { } biomeId ? TidyName(biomeId) : null;
        var facts = new List<string?> { dimension is not null && biome is not null ? $"{dimension} - {biome}" : dimension ?? biome };

        if (show.Quests && state.Live is not null)
            facts.Add(state.Live.Quests is { } quests ? $"Quests: {quests.Done} of {quests.Total}" : null);

        if (show.Advancement)
            facts.Add(state.Player?.Advancement is { } advancement ? $"Latest advancement: {advancement}" : null);

        if (show.HeldItem && state.Live is not null)
            facts.Add(state.Live.HeldItem is { } item ? $"Holding: {item}" : null);

        return facts;
    }

    private static bool UsesLive(IPluginSettings settings) => settings.Get(LiveSetting, false);

    private static string TidyName(string id) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id[(id.LastIndexOfAny([':', '/']) + 1)..].Replace('_', ' '));

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await PollAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _context.Log.Warn("Reading Minecraft failed.", exception);
                _context.ReportHealth(PluginHealth.Degraded, "Couldn't read Minecraft; check the log.");
            }

            try
            {
                await Task.Delay(PollInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        if (_game is not { } known || !IsRunning(known))
        {
            _game = FindGame();
            _instance = null;
            _log = null;
            _pack = new MinecraftPack("Minecraft");
            _loggedPlace = null;
            _scripted = false;
            _liveMissingSince = null;
            _icon = null;
            _buttons = [];
            _iconTriedAt = default;
            _players = null;
            _askedServer = null;
        }

        if (_game is not { } game)
        {
            _context.ReportHealth(PluginHealth.Waiting, "Minecraft isn't running.");
            await ShowAsync(null);
            return;
        }

        var now = DateTimeOffset.UtcNow;

        if (_log is null && MinecraftInstance.Find(_folders, game.StartedAt) is { } instance)
        {
            _instance = instance;
            _pack = instance.Pack();
            _log = new MinecraftLog(instance.LogFile);
            _context.Log.Info($"{_pack.Name} {_pack.Version} is running.");
            _scripted = UseScript(instance);
        }

        _log?.Update(now);
        var place = _log?.Place ?? new MinecraftPlace(PlaceKind.Menu);

        if (place != _loggedPlace)
        {
            _loggedPlace = place;
            _context.Log.Info($"Minecraft: {place.Kind} {place.Dimension}".TrimEnd() + ".");
        }

        if (_icon is null && now - _iconTriedAt >= IconRetry && _log is not null)
        {
            _iconTriedAt = now;
            (_icon, _buttons) = await LookUpPackAsync(_pack, token);
        }

        var live = _scripted ? _instance?.Live(now.UtcDateTime) : null;
        var lost = _log is null && now - game.StartedAt >= FolderGrace;
        _liveMissingSince = _scripted && live is null && place.Kind != PlaceKind.Menu ? _liveMissingSince ?? now : null;
        var problem = lost ? "Couldn't find your Minecraft folder; add it below."
            : _instance?.OwnCard() is { } howToTurnOff ? $"{_pack.Name} shows its own Discord card too, which can hide this one. {howToTurnOff}"
            : now - _liveMissingSince >= LiveGrace ? "The live details aren't loaded yet. Press F3+T in the game."
            : null;
        _context.ReportHealth(problem is null ? PluginHealth.Healthy : PluginHealth.Degraded, problem ?? $"Showing {_pack.Name}.");
        (string Host, int Port)? server = place is { Kind: PlaceKind.Server, Host: { } host } ? (host, place.Port) : null;

        if (server != _askedServer)
            _players = null;

        if (_show.Players && server is { } asked && (server != _askedServer || now - _askedAt >= PlayersInterval))
        {
            _askedAt = now;
            _players = await MinecraftServer.PlayersAsync(asked.Host, asked.Port, token);
        }

        _askedServer = server;
        var state = new MinecraftState(_pack, place, game.StartedAt)
        {
            ServerName = _show.ServerName && server is { } named ? _instance?.ServerName(named.Host, named.Port) : null,
            Players = _players,
            Player = _log?.Player,
            Game = _log?.Game,
            Icon = _icon,
            Buttons = _buttons,
            Live = live
        };
        await ShowAsync(Card(state, _show, (int)(now.ToUnixTimeSeconds() / (long)Turn.TotalSeconds)));
    }

    private bool UseScript(MinecraftInstance instance)
    {
        try
        {
            return instance.UseScript(_live);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _context.Log.Warn("Changing the modpack's script failed.", exception);
            return false;
        }
    }

    private async Task<(string? Icon, IReadOnlyList<PresenceButton> Buttons)> LookUpPackAsync(MinecraftPack pack, CancellationToken token)
    {
        try
        {
            if (pack.ModrinthId is { } modrinth)
            {
                var id = Uri.EscapeDataString(modrinth);

                return (ParseUrl(await _http.GetStringAsync($"https://api.modrinth.com/v2/project/{id}", token), "icon_url"), PageButton($"https://modrinth.com/modpack/{id}"));
            }

            if (pack.CurseForgeId is not { } curseForge)
                return (null, []);

            var json = await _http.GetStringAsync($"https://api.cfwidget.com/{Uri.EscapeDataString(curseForge)}", token);

            return (ParseUrl(json, "thumbnail"),
                ParseUrl(json, "urls", "curseforge") is { } page && page.StartsWith(CurseForge, StringComparison.Ordinal) ? PageButton(page) : []);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
        {
            _context.Log.Warn("Looking up the modpack failed.", exception);
            return (null, []);
        }
    }

    private static IReadOnlyList<PresenceButton> PageButton(string page) => [new PresenceButton("View Modpack", new Uri(page))];

    private async Task ShowAsync(PresenceActivity? activity)
    {
        if (activity == _shown)
            return;

        _shown = activity;

        if (activity is null)
            await _context.Activity.ClearAsync();
        else
            await _context.Activity.ReportAsync(activity);
    }

    private static (int ProcessId, DateTime StartedAt)? FindGame()
    {
        (int ProcessId, DateTime StartedAt)? newest = null;

        foreach (var process in Processes.SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                if (StartTime(process) is { } startedAt && !(newest?.StartedAt > startedAt) && HasGameWindow(process))
                    newest = (process.Id, startedAt);
            }
        }

        return newest;
    }

    private static bool IsRunning((int ProcessId, DateTime StartedAt) game)
    {
        try
        {
            using var process = Process.GetProcessById(game.ProcessId);

            return StartTime(process) == game.StartedAt;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static DateTime? StartTime(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static bool HasGameWindow(Process process)
    {
        var name = new char[64];
        var length = GetClassName(process.MainWindowHandle, name, name.Length);

        return WindowClasses.Contains(new string(name, 0, length));
    }

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, [Out] char[] name, int capacity);
}
