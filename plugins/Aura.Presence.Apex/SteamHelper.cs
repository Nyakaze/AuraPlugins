using System.Runtime.InteropServices;
using System.Text;

namespace Aura.Presence.Apex;

internal static unsafe class SteamHelper
{
    private static readonly string[] Keys = ["status", "gamemode", "level", "squadsleft", "steam_player_group_size", "friendlyscore", "enemyscore"];

    private static int Main(string[] args)
    {
        if (args is not [var folder, var id] || !ulong.TryParse(id, out var account))
            return 2;

        var library = NativeLibrary.Load(Path.Combine(folder, "steam_api64.dll"));
        var init = (delegate* unmanaged<byte>)NativeLibrary.GetExport(library, "SteamAPI_Init");
        var shutdown = (delegate* unmanaged<void>)NativeLibrary.GetExport(library, "SteamAPI_Shutdown");
        var runCallbacks = (delegate* unmanaged<void>)NativeLibrary.GetExport(library, "SteamAPI_RunCallbacks");
        var user = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "SteamAPI_GetHSteamUser");
        var findInterface = (delegate* unmanaged<int, byte*, nint>)NativeLibrary.GetExport(library, "SteamInternal_FindOrCreateUserInterface");
        var presence = (delegate* unmanaged<nint, ulong, byte*, byte*>)NativeLibrary.GetExport(library, "SteamAPI_ISteamFriends_GetFriendRichPresence");

        if (init() == 0)
            return 3;

        nint friends;

        fixed (byte* version = "SteamFriends017"u8)
            friends = findInterface(user(), version);

        if (friends == 0)
            return 4;

        while (Console.ReadLine() is not null)
        {
            runCallbacks();
            var answer = new StringBuilder(ApexSteam.Marker);

            foreach (var key in Keys)
            {
                fixed (byte* name = Encoding.UTF8.GetBytes(key + "\0"))
                {
                    if (Marshal.PtrToStringUTF8((nint)presence(friends, account, name)) is { Length: > 0 } value)
                        answer.Append('\t').Append(key).Append('=').Append(value.ReplaceLineEndings(" ").Replace('\t', ' '));
                }
            }

            Console.WriteLine(answer);
        }

        shutdown();
        return 0;
    }
}
