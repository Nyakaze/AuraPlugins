using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Aura.Presence.Minecraft;

public sealed record MinecraftPack(string Name, string? Version = null, string? ModrinthId = null, string? CurseForgeId = null);

public sealed partial record MinecraftInstance(string GameFolder)
{
    private const int DefaultPort = 25565;
    private const string ScriptName = "aura_presence.js";

    private static readonly TimeSpan LiveFor = TimeSpan.FromSeconds(30);

    public string LogFile => Path.Combine(GameFolder, "logs", "latest.log");

    private string LiveFile => Path.Combine(GameFolder, "local", "aura-presence.json");

    public static MinecraftInstance? Find(IEnumerable<string> folders, DateTime startedAt) =>
        folders.Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateDirectories(folder).Prepend(folder))
            .SelectMany(folder => new[] { folder, Path.Combine(folder, "minecraft"), Path.Combine(folder, ".minecraft") })
            .Select(folder => new MinecraftInstance(folder))
            .Where(instance => File.Exists(instance.LogFile))
            .Select(instance => (Instance: instance, Written: File.GetLastWriteTimeUtc(instance.LogFile)))
            .Where(found => found.Written >= startedAt)
            .OrderByDescending(found => found.Written)
            .FirstOrDefault().Instance;

    public MinecraftPack Pack()
    {
        var folder = Path.GetDirectoryName(GameFolder)!;
        var pack = new MinecraftPack("Minecraft");

        if (ReadText(Path.Combine(folder, "instance.cfg")) is { } settings)
        {
            string? Value(string key) =>
                Regex.Match(settings, $@"^{key}=(.*?)\r?$", RegexOptions.Multiline).Groups[1].Value.Trim('"') is { Length: > 0 } value ? value : null;

            if (Value("ManagedPackName") is { } name)
            {
                var id = Value("ManagedPackID");
                var modrinth = Value("ManagedPackType") == "modrinth";
                pack = new MinecraftPack(name, Value("ManagedPackVersionName"), modrinth ? id : null, modrinth ? null : id);
            }
        }
        else if (Path.GetFileName(folder).ToLowerInvariant() is "instances" or "profiles")
        {
            pack = new MinecraftPack(Path.GetFileName(GameFolder));
        }

        return ReadText(Path.Combine(GameFolder, "config", "bcc-common.toml")) is { } config && ProjectId().Match(config) is { Success: true } project
            ? pack with { CurseForgeId = pack.CurseForgeId ?? project.Groups["id"].Value }
            : pack;
    }

    public string? ServerName(string host, int port)
    {
        try
        {
            var root = new Nbt(File.ReadAllBytes(Path.Combine(GameFolder, "servers.dat"))).Root();
            var address = port == DefaultPort ? host : $"{host}:{port}";
            var saved = (root.GetValueOrDefault("servers") as List<object?> ?? []).OfType<Dictionary<string, object?>>()
                .FirstOrDefault(server => server.GetValueOrDefault("ip") is string ip &&
                                          (ip.Equals(address, StringComparison.OrdinalIgnoreCase) ||
                                           ip.Equals($"{address}:{DefaultPort}", StringComparison.OrdinalIgnoreCase)));
            var name = Formatting().Replace(saved?.GetValueOrDefault("name") as string ?? "", "").Trim();

            return name.Length == 0 || name.Contains(host, StringComparison.OrdinalIgnoreCase) || Address().IsMatch(name) ? null : name;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    public string? OwnCard()
    {
        string? Config(string name) => ReadText(Path.Combine(GameFolder, "config", name));
        var tweaks = Config("allthetweaks-client.toml");
        var tweaksForAll = TweaksForAll().Match(Config("allthetweaks-common.toml") ?? "").Groups["on"].Value;

        if (tweaksForAll != "false" && (tweaks is null ? tweaksForAll == "true" : TweaksCard().IsMatch(tweaks)) && HasMod("allthetweaks"))
            return tweaks is null
                ? "Set discord to false in config\\allthetweaks-common.toml and restart the game."
                : "In the game, open Mods → AllTheTweaks → Config and turn off \"Discord Rich Presence Enabled\".";

        return SimpleCard().Match(Config("sdrp-common.json5") ?? Config("sdrp-common.json") ?? "").Groups["on"].Value == "true" &&
               (HasMod("SimpleDiscordRichPresence") || HasMod("sdrp"))
            ? "Set \"enabled\" to false in config\\sdrp-common.json5 and restart the game."
            : null;
    }

    public bool UseScript(bool wanted)
    {
        var folder = Path.Combine(GameFolder, "kubejs", "client_scripts");
        var file = Path.Combine(folder, ScriptName);

        if (!Directory.Exists(folder))
            return false;

        if (!wanted)
        {
            File.Delete(file);

            if (File.Exists(LiveFile))
                File.Delete(LiveFile);

            return false;
        }

        using var reader = new StreamReader(typeof(MinecraftInstance).Assembly.GetManifestResourceStream(ScriptName)!);
        var script = reader.ReadToEnd();

        if (ReadText(file) != script)
            File.WriteAllText(file, script);

        return true;
    }

    public MinecraftLive? Live(DateTime now)
    {
        try
        {
            if (now - File.GetLastWriteTimeUtc(LiveFile) > LiveFor)
                return null;

            using var reader = new StreamReader(new FileStream(LiveFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            return MinecraftLive.Parse(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool HasMod(string name)
    {
        var mods = Path.Combine(GameFolder, "mods");

        return Directory.Exists(mods) && Directory.EnumerateFiles(mods, $"{name}*.jar").Any();
    }

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\s*modpackProjectID\s*=\s*(?<id>[1-9]\d*)", RegexOptions.Multiline)]
    private static partial Regex ProjectId();

    [GeneratedRegex(@"^\s*rpc_enabled\s*=\s*true\b", RegexOptions.Multiline)]
    private static partial Regex TweaksCard();

    [GeneratedRegex(@"^\s*discord\s*=\s*(?<on>true|false)\b", RegexOptions.Multiline)]
    private static partial Regex TweaksForAll();

    [GeneratedRegex("""^\s*"enabled"\s*:\s*(?<on>true|false)\b""", RegexOptions.Multiline)]
    private static partial Regex SimpleCard();

    [GeneratedRegex("§.|�")]
    private static partial Regex Formatting();

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b|[a-z0-9-]+\.[a-z]{2,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    private sealed class Nbt(byte[] data)
    {
        private const int MaxDepth = 32;

        private int _position;

        public Dictionary<string, object?> Root()
        {
            var type = Take(1)[0];
            Text();

            return Value(type, 0) as Dictionary<string, object?> ?? throw new InvalidDataException();
        }

        private object? Value(byte type, int depth)
        {
            if (depth > MaxDepth)
                throw new InvalidDataException();

            switch (type)
            {
                case 8:
                    return Text();
                case 9:
                    var itemType = Take(1)[0];
                    var items = new List<object?>();

                    for (var left = Length(); left > 0; left--)
                        items.Add(Value(itemType, depth + 1));

                    return items;
                case 10:
                    var values = new Dictionary<string, object?>();

                    while (Take(1)[0] is not 0 and var valueType)
                        values[Text()] = Value(valueType, depth + 1);

                    return values;
                default:
                    Take(type switch
                    {
                        1 => 1,
                        2 => 2,
                        3 or 5 => 4,
                        4 or 6 => 8,
                        7 => Length(),
                        11 => Length() * 4L,
                        12 => Length() * 8L,
                        _ => throw new InvalidDataException()
                    });
                    return null;
            }
        }

        private int Length() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

        private string Text() => Encoding.UTF8.GetString(Take(BinaryPrimitives.ReadUInt16BigEndian(Take(2))));

        private ReadOnlySpan<byte> Take(long count)
        {
            if (count < 0 || count > data.Length - _position)
                throw new InvalidDataException();

            _position += (int)count;

            return data.AsSpan(_position - (int)count, (int)count);
        }
    }
}
