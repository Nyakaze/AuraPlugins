using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Aura.Presence.Apex;

public sealed unsafe class ApexSteam : IDisposable
{
    public const int AppId = 1172470;

    private const ulong IndividualAccountBase = 76561197960265728;
    private const string AppIdVariable = "SteamAppId";
    private const string SteamKey = @"HKEY_CURRENT_USER\Software\Valve\Steam";

    private static readonly string[] Keys = ["status", "gamemode", "level", "squadsleft", "steam_player_group_size", "friendlyscore", "enemyscore"];

    private readonly nint _library;
    private readonly delegate* unmanaged<byte> _init;
    private readonly delegate* unmanaged<void> _shutdown;
    private readonly delegate* unmanaged<int> _user;
    private readonly delegate* unmanaged<int, byte*, nint> _interface;
    private readonly delegate* unmanaged<nint, ulong, byte*, byte*> _presence;

    public ApexSteam(string folder)
    {
        _library = NativeLibrary.Load(Path.Combine(folder, "steam_api64.dll"));

        try
        {
            _init = (delegate* unmanaged<byte>)NativeLibrary.GetExport(_library, "SteamAPI_Init");
            _shutdown = (delegate* unmanaged<void>)NativeLibrary.GetExport(_library, "SteamAPI_Shutdown");
            _user = (delegate* unmanaged<int>)NativeLibrary.GetExport(_library, "SteamAPI_GetHSteamUser");
            _interface = (delegate* unmanaged<int, byte*, nint>)NativeLibrary.GetExport(_library, "SteamInternal_FindOrCreateUserInterface");
            _presence = (delegate* unmanaged<nint, ulong, byte*, byte*>)NativeLibrary.GetExport(_library, "SteamAPI_ISteamFriends_GetFriendRichPresence");
        }
        catch
        {
            NativeLibrary.Free(_library);
            throw;
        }
    }

    public static string? InstallFolder() =>
        RegistryValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {AppId}", "InstallLocation") as string;

    public static uint? SteamAccount() =>
        RegistryValue(SteamKey, "RunningAppID") is AppId && RegistryValue($@"{SteamKey}\ActiveProcess", "ActiveUser") is int account and > 0
            ? (uint)account
            : null;

    private static object? RegistryValue(string key, string name) =>
        OperatingSystem.IsWindows() ? Registry.GetValue(key, name, null) : null;

    public Dictionary<string, string>? Read()
    {
        if (SteamAccount() is not { } account)
            return null;

        var previous = Environment.GetEnvironmentVariable(AppIdVariable);
        bool connected;

        try
        {
            Environment.SetEnvironmentVariable(AppIdVariable, AppId.ToString());
            connected = _init() != 0;
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppIdVariable, previous);
        }

        if (!connected)
            return null;

        try
        {
            nint friends;

            fixed (byte* version = "SteamFriends017"u8)
                friends = _interface(_user(), version);

            if (friends == 0)
                return null;

            var values = new Dictionary<string, string>();

            foreach (var key in Keys)
            {
                fixed (byte* name = Encoding.UTF8.GetBytes(key + "\0"))
                {
                    if (Marshal.PtrToStringUTF8((nint)_presence(friends, IndividualAccountBase + account, name)) is { Length: > 0 } value)
                        values[key] = value;
                }
            }

            return values;
        }
        finally
        {
            _shutdown();
        }
    }

    public void Dispose() => NativeLibrary.Free(_library);
}
