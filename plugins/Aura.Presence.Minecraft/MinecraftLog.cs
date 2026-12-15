using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Aura.Presence.Minecraft;

public enum PlaceKind { Menu, World, Singleplayer, Server }

public sealed record MinecraftPlace(PlaceKind Kind, string? Host = null, int Port = 0, string? Dimension = null);

public sealed record MinecraftPlayer(string Name, string? Advancement = null);

public sealed partial class MinecraftLog(string path)
{
    private static readonly TimeSpan MoveGrace = TimeSpan.FromSeconds(10);
    private static readonly MinecraftPlace Menu = new(PlaceKind.Menu);
    private static readonly string[] Leaving =
    [
        "Client disconnected with reason: ",
        "Couldn't connect to server",
        "Stopping singleplayer server"
    ];

    private long _position;
    private byte[] _rest = [];
    private MinecraftPlace _entered = Menu;
    private string? _dimension;
    private DateTimeOffset? _stoppedAt;
    private bool _away;

    public string Path { get; } = path;

    public MinecraftPlace Place => _away || _entered == Menu ? Menu : _entered with { Dimension = _dimension };

    public MinecraftPlayer? Player { get; private set; }

    public string? Game { get; private set; }

    public void Update(DateTimeOffset now)
    {
        foreach (var line in NewLines())
            Read(line, now);

        Settle(now);
    }

    public void Read(string line, DateTimeOffset now)
    {
        if (LogLine().Match(line) is not { Success: true } parsed)
            return;

        var message = parsed.Groups["message"].Value;

        if (Connecting().Match(message) is { Success: true } server &&
            ushort.TryParse(server.Groups["port"].ValueSpan, CultureInfo.InvariantCulture, out var port))
            Enter(new MinecraftPlace(PlaceKind.Server, server.Groups["host"].Value, port));
        else if (message.StartsWith("Starting integrated minecraft server", StringComparison.Ordinal))
            Enter(new MinecraftPlace(PlaceKind.Singleplayer));
        else if (Leaving.Any(leaving => message.StartsWith(leaving, StringComparison.Ordinal)))
            Enter(Menu);
        else if (message == "Stopping worker threads")
            _stoppedAt = now;
        else if (WorkersStarted().IsMatch(message))
            Return();
        else if (Pipeline().Match(message) is { Success: true } pipeline)
            _dimension = pipeline.Groups["dimension"].Value;
        else if (User().Match(message) is { Success: true } user)
            Player = new MinecraftPlayer(user.Groups["name"].Value);
        else if (Advancement().Match(message) is { Success: true } advancement && advancement.Groups["name"].Value == Player?.Name)
            Player = Player with { Advancement = advancement.Groups["title"].Value };
        else if (ForgeVersion().Match(message) is { Success: true } forge)
            Game = $"Minecraft {forge.Groups["version"].Value} ({forge.Groups["loader"].Value})";
        else if (FabricVersion().Match(message) is { Success: true } fabric)
            Game = $"Minecraft {fabric.Groups["version"].Value} ({fabric.Groups["loader"].Value})";
    }

    public void Settle(DateTimeOffset now)
    {
        if (now - _stoppedAt >= MoveGrace)
            _away = true;
    }

    private void Enter(MinecraftPlace place)
    {
        _entered = place;
        _dimension = null;
        _stoppedAt = null;
        _away = false;
    }

    private void Return()
    {
        _stoppedAt = null;
        _away = false;

        if (_entered == Menu)
            _entered = new MinecraftPlace(PlaceKind.World);
    }

    private string[] NewLines()
    {
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        if (stream.Length < _position)
        {
            _position = 0;
            _rest = [];
        }

        stream.Position = _position;
        var fresh = new byte[stream.Length - _position];
        stream.ReadExactly(fresh);
        _position += fresh.Length;

        byte[] bytes = [.. _rest, .. fresh];
        var end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
        _rest = bytes[end..];

        return Encoding.UTF8.GetString(bytes, 0, end).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    [GeneratedRegex(@"^\[[^\]]*\] \[[^\]]*\](?: \[[^\]]*\])?: (?<message>.*)$")]
    private static partial Regex LogLine();

    [GeneratedRegex(@"^Connecting to (?<host>[^\s,]+), (?<port>\d+)$")]
    private static partial Regex Connecting();

    [GeneratedRegex(@"^Started \d+ worker threads$")]
    private static partial Regex WorkersStarted();

    [GeneratedRegex(@"^(?:Creating pipeline for dimension |Reloading pipeline on dimension change: \S+ => )(?<dimension>[a-z0-9_.-]+:[a-z0-9_./-]+)$")]
    private static partial Regex Pipeline();

    [GeneratedRegex(@"^Setting user: (?<name>[A-Za-z0-9_]{1,16})$")]
    private static partial Regex User();

    [GeneratedRegex(@"^\[CHAT\] (?<name>[A-Za-z0-9_]{1,16}) has (?:made the advancement|completed the challenge|reached the goal) \[(?<title>.+)\]$")]
    private static partial Regex Advancement();

    [GeneratedRegex(@"^(?<loader>NeoForge|Forge) mod loading, version \S+, for MC (?<version>[\w.+-]+)")]
    private static partial Regex ForgeVersion();

    [GeneratedRegex(@"^Loading Minecraft (?<version>[\w.+-]+) with (?<loader>Fabric|Quilt) Loader ")]
    private static partial Regex FabricVersion();
}
