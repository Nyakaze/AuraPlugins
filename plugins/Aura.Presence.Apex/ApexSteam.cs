using System.Diagnostics;
using Microsoft.Win32;

namespace Aura.Presence.Apex;

public sealed class ApexSteam(string folder, ulong account) : IDisposable
{
    public const int AppId = 1172470;

    internal const string Marker = "apex-presence";

    private const ulong IndividualAccountBase = 76561197960265728;
    private const string SteamKey = @"HKEY_CURRENT_USER\Software\Valve\Steam";

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    private Process? _helper;

    public static string? InstallFolder() =>
        RegistryValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {AppId}", "InstallLocation") as string;

    public static ulong? SteamAccount() =>
        RegistryValue(SteamKey, "RunningAppID") is AppId && RegistryValue($@"{SteamKey}\ActiveProcess", "ActiveUser") is int account and > 0
            ? IndividualAccountBase + (uint)account
            : null;

    private static object? RegistryValue(string key, string name) =>
        OperatingSystem.IsWindows() ? Registry.GetValue(key, name, null) : null;

    public static Dictionary<string, string>? Parse(string line)
    {
        var parts = line.Split('\t');

        return parts[0] != Marker ? null : parts.Skip(1)
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1]);
    }

    public async Task<Dictionary<string, string>> ReadAsync(CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(AnswerTimeout);

        try
        {
            _helper ??= Start();
            await _helper.StandardInput.WriteLineAsync().WaitAsync(limit.Token);
            await _helper.StandardInput.FlushAsync(limit.Token).WaitAsync(limit.Token);

            while (await _helper.StandardOutput.ReadLineAsync(limit.Token).AsTask().WaitAsync(limit.Token) is { } line)
            {
                if (Parse(line) is { } values)
                    return values;
            }

            await _helper.WaitForExitAsync(limit.Token);
            throw new IOException($"The Steam helper ended with code {_helper.ExitCode}.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _helper?.Kill();
        _helper?.Dispose();
        _helper = null;
    }

    private Process Start() => Process.Start(new ProcessStartInfo(Path.ChangeExtension(typeof(ApexSteam).Assembly.Location, ".exe"))
    {
        ArgumentList = { folder, account.ToString() },
        Environment = { ["SteamAppId"] = AppId.ToString() },
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        CreateNoWindow = true,
        UseShellExecute = false
    })!;
}
