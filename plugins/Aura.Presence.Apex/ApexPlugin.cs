using System.Globalization;
using System.Text.RegularExpressions;
using Aura.Presence.Sdk;

namespace Aura.Presence.Apex;

public enum ApexPhase { None, Menu, Lobby, FiringRange, Training, Match }

public sealed record CardOptions(bool Match, bool Progress, bool Party, bool Timer);

public sealed class MatchClock
{
    private ApexPhase _phase;
    private string? _status;
    private DateTimeOffset _statusSince;
    private int _squads;

    public DateTimeOffset Start { get; private set; }

    public void Update(IReadOnlyDictionary<string, string>? values, DateTimeOffset at)
    {
        var phase = ApexPlugin.Phase(values);
        var status = values?.GetValueOrDefault("status");
        int? squads = status?.Contains("SQUADSLEFT", StringComparison.OrdinalIgnoreCase) == true &&
                      int.TryParse(values!.GetValueOrDefault("squadsleft"), out var left) ? left : null;

        if (phase != _phase)
            Start = at;
        else if (squads > _squads)
            Start = _status?.Contains("_SHORT", StringComparison.OrdinalIgnoreCase) == true ? _statusSince : at;

        if (status != _status)
            (_status, _statusSince) = (status, at);

        if (squads is { } count)
            _squads = count;

        _phase = phase;
    }
}

public sealed partial class ApexPlugin : IPresencePlugin
{
    public const string IconUrl = "https://cdn.discordapp.com/app-icons/542075586886107149/91fac0600c5b6527c1aea95a93c6a8e0.png?size=512";

    private const string MatchSetting = "showMatch";
    private const string ProgressSetting = "showProgress";
    private const string PartySetting = "showParty";
    private const string TimerSetting = "showTimer";
    private const string ShownCard = "On your activity";

    private static readonly string[] Processes = ["r5apex_dx12", "r5apex"];
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private const int MaxSteamFailures = 3;

    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private CardOptions _show = new(true, true, true, true);
    private DateTimeOffset? _gameStart;
    private MatchClock _clock = new();
    private string? _seen;
    private ApexSteam? _steam;
    private int _steamFailures;
    private PresenceActivity? _shown;

    public string Id => "apex-legends";

    public string DisplayName => "Apex Legends";

    public int DefaultPriority => 100;

    public string Description =>
        "Shows your Apex Legends mode, map, squads left and party on your profile. Needs the Steam version; nothing to set up.";

    public IReadOnlyList<PluginSetting> Settings =>
    [
        new ToggleSetting(MatchSetting, "Mode and map", true, "Such as \"Trios - Kings Canyon\". Off, your activity says \"In a match\" or \"Lobby\".") { Card = ShownCard },
        new ToggleSetting(ProgressSetting, "Squads left and score", true, "How many squads are left, or the score in team modes.") { Card = ShownCard },
        new ToggleSetting(PartySetting, "Party", true, "How many people are in your party.") { Card = ShownCard },
        new ToggleSetting(TimerSetting, "Time", true, "How long your match has been going, or how long the game has been open.") { Card = ShownCard }
    ];

    public Task StartAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        _context = context;
        _show = new CardOptions(
            context.Settings.Get(MatchSetting, true),
            context.Settings.Get(ProgressSetting, true),
            context.Settings.Get(PartySetting, true),
            context.Settings.Get(TimerSetting, true));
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

        _steam?.Dispose();
        _steam = null;
        _lifetime?.Dispose();
    }

    private static readonly Dictionary<string, string> Modes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PL_TRIO"] = "Trios",
        ["PL_DUO"] = "Duos",
        ["PL_RANKED_LEAGUES"] = "Ranked",
        ["GAMEMODE_ARENAS_RANKED"] = "Ranked Arenas",
        ["GAME_MODE_GUNGAME"] = "Gun Run",
        ["TDM_NAME"] = "Team Deathmatch"
    };

    private static readonly Dictionary<string, string> Maps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["canyonlands"] = "Kings Canyon",
        ["desertlands"] = "World's Edge",
        ["tropic_island"] = "Storm Point",
        ["divided_moon"] = "Broken Moon",
        ["district"] = "E-District",
        ["arena_phase_runner"] = "Phase Runner",
        ["aqueduct"] = "Overflow",
        ["arena_skygarden"] = "Encore",
        ["arena_composite"] = "Drop-Off",
        ["arena_habitat"] = "Habitat 4",
        ["lab"] = "Hammond Labs",
        ["caustic"] = "Caustic Treatment",
        ["production"] = "Production Yard",
        ["skulltown"] = "Skull Town",
        ["dome"] = "Phase Runner",
        ["wattson"] = "Wattson's Pylon",
        ["amps"] = "ZEUS Station"
    };

    public static ApexPhase Phase(IReadOnlyDictionary<string, string>? values) =>
        values?.GetValueOrDefault("status")?.ToUpperInvariant() switch
        {
            "#MAINMENU" => ApexPhase.Menu,
            "#PL_FIRINGRANGE" => ApexPhase.FiringRange,
            "#PL_TRAINING" => ApexPhase.Training,
            { } status when status.StartsWith("#RICHPRESENCE_PARTY_LOBBY", StringComparison.Ordinal) => ApexPhase.Lobby,
            { } status when status.StartsWith("#RICHPRESENCE_PLAYING", StringComparison.Ordinal) => ApexPhase.Match,
            _ => ApexPhase.None
        };

    public static string? ModeName(string? token)
    {
        var name = token?.TrimStart('#');

        if (string.IsNullOrEmpty(name))
            return null;

        return Modes.GetValueOrDefault(name) ?? Tidy(ModePrefix().Replace(name, ""));
    }

    public static string? MapName(string? token)
    {
        var parts = token?.TrimStart('#').ToLowerInvariant().Split('_').TakeWhile(part => !MapSuffix().IsMatch(part));
        var name = parts is null ? "" : MapPrefix().Replace(string.Join('_', parts), "");

        return name.Length == 0 ? null : Maps.GetValueOrDefault(name) ?? Tidy(name);
    }

    public static PresenceActivity Card(IReadOnlyDictionary<string, string>? values, DateTimeOffset startedAt, CardOptions show)
    {
        string? Value(string key) => values?.GetValueOrDefault(key);

        var phase = Phase(values);
        var mode = show.Match ? ModeName(Value("gamemode")) : null;
        var map = show.Match && phase == ApexPhase.Match ? MapName(Value("level")) : null;
        var status = Value("status")?.ToUpperInvariant() ?? "";
        var duo = string.Equals(Value("gamemode"), "#PL_DUO", StringComparison.OrdinalIgnoreCase);

        return new PresenceActivity
        {
            Kind = ActivityKind.Playing,
            Name = "Apex Legends",
            Details = phase switch
            {
                ApexPhase.Match => mode is not null && map is not null ? $"{mode} - {map}" : mode ?? map ?? "In a match",
                ApexPhase.Lobby => mode is null ? "Lobby" : $"Lobby - {mode}",
                ApexPhase.FiringRange => "Firing Range",
                ApexPhase.Training => "Training",
                ApexPhase.Menu => "In the menu",
                _ => null
            },
            State = !show.Progress || phase != ApexPhase.Match ? null
                : status.Contains("SQUADSLEFT") && int.TryParse(Value("squadsleft"), out var squads)
                    ? squads == 1 ? "1 squad left" : $"{squads} squads left"
                : status.Contains("TEAMSCORES") && Value("friendlyscore") is { } friendly && Value("enemyscore") is { } enemy
                    ? $"{friendly} - {enemy}"
                : null,
            Party = show.Party && int.TryParse(Value("steam_player_group_size"), out var size) && size > 0
                ? new PresenceParty(size, Math.Max(size, duo ? 2 : 3))
                : null,
            LargeImage = new PresenceImage(IconUrl, map ?? "Apex Legends"),
            StartedAt = show.Timer ? startedAt : null
        };
    }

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
                _context.Log.Warn("Reading Apex Legends failed.", exception);
                _context.ReportHealth(PluginHealth.Degraded, "Couldn't read Apex Legends; check the log.");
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
        if (!Running())
        {
            if (_gameStart is not null)
                _context.Log.Info("Apex Legends closed.");

            _steam?.Dispose();
            _steam = null;
            _steamFailures = 0;
            _gameStart = null;
            _clock = new MatchClock();
            _seen = null;
            _context.ReportHealth(PluginHealth.Waiting, "Apex Legends isn't running.");
            await ShowAsync(null);
            return;
        }

        var now = DateTimeOffset.UtcNow;

        if (_gameStart is null)
        {
            _gameStart = now;
            _context.Log.Info("Apex Legends is running.");
        }

        var values = await ReadSteamAsync(token);
        var phase = Phase(values);
        _clock.Update(values, now);

        var seen = values is null ? "no Steam status" : $"{phase} {values.GetValueOrDefault("status")} {values.GetValueOrDefault("gamemode")} {values.GetValueOrDefault("level")}";

        if (seen != _seen)
        {
            _seen = seen;
            _context.Log.Info($"Apex: {seen}.");
        }

        _context.ReportHealth(values is null && _steamFailures > 0 ? PluginHealth.Degraded : PluginHealth.Healthy,
            values is not null ? "Showing Apex Legends." :
            _steamFailures > 0 ? "Couldn't read Apex's status from Steam; check the log." :
            "Showing Apex Legends. Mode and map need the Steam version.");
        await ShowAsync(Card(values, phase == ApexPhase.Match ? _clock.Start : _gameStart.Value, _show));
    }

    private async Task<Dictionary<string, string>?> ReadSteamAsync(CancellationToken token)
    {
        if (_steamFailures >= MaxSteamFailures || ApexSteam.SteamAccount() is not { } account)
            return null;

        try
        {
            _steam ??= new ApexSteam(ApexSteam.InstallFolder() ?? throw new DirectoryNotFoundException("Steam has no folder for Apex Legends."), account);
            var values = await _steam.ReadAsync(token);
            _steamFailures = 0;
            return values;
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            _steamFailures++;
            _context.Log.Warn(_steamFailures < MaxSteamFailures
                ? "Couldn't read Apex's status from Steam; trying again."
                : "Couldn't read Apex's status from Steam; showing the plain card until Apex restarts.", exception);
            return null;
        }
    }

    private static bool Running()
    {
        foreach (var name in Processes)
        {
            var found = System.Diagnostics.Process.GetProcessesByName(name);

            foreach (var process in found)
                process.Dispose();

            if (found.Length > 0)
                return true;
        }

        return false;
    }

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

    private static string Tidy(string name) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' ').ToLowerInvariant());

    [GeneratedRegex("^(PL|GAMEMODE|GAME_MODE)_", RegexOptions.IgnoreCase)]
    private static partial Regex ModePrefix();

    [GeneratedRegex("^(mp_rr_|mp_|freedm_map_name_|control_map_name_)")]
    private static partial Regex MapPrefix();

    [GeneratedRegex(@"^(mu\d+|hu|desc|night|holiday|64k|staging)$")]
    private static partial Regex MapSuffix();
}
