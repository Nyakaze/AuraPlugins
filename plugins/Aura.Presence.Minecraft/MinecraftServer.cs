using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aura.Presence.Sdk;

namespace Aura.Presence.Minecraft;

public static class MinecraftServer
{
    private const int DefaultPort = 25565;
    private const int MaxAnswer = 1024 * 1024;
    private const ushort ServiceRecord = 33;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public static async Task<PresenceParty?> PlayersAsync(string host, int port, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Patience);

        try
        {
            return ParsePlayers(await StatusAsync(host, port, limit.Token));
        }
        catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or ArgumentException ||
                                          exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            return null;
        }
    }

    public static PresenceParty? ParsePlayers(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var players = document.RootElement.GetProperty("players");

            return players.GetProperty("online").TryGetInt32(out var online) && online > 0 && players.GetProperty("max").TryGetInt32(out var max)
                ? new PresenceParty(online, Math.Max(online, max))
                : null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<string> StatusAsync(string host, int port, CancellationToken token)
    {
        var target = port == DefaultPort ? await Task.Run(() => Redirect(host), CancellationToken.None).WaitAsync(token) : null;
        using var client = new TcpClient();
        await client.ConnectAsync(target?.Host ?? host, target?.Port ?? port, token);
        await using var stream = client.GetStream();

        var name = Encoding.UTF8.GetBytes(host);
        var portBytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(portBytes, (ushort)port);
        byte[] handshake = [0, .. VarInt(-1), .. VarInt(name.Length), .. name, .. portBytes, 1];
        await stream.WriteAsync((byte[])[.. VarInt(handshake.Length), .. handshake, 1, 0], token);

        await ReadVarIntAsync(stream, token);

        if (await ReadVarIntAsync(stream, token) != 0)
            throw new InvalidDataException();

        var length = await ReadVarIntAsync(stream, token);

        if (length is < 0 or > MaxAnswer)
            throw new InvalidDataException();

        var json = new byte[length];
        await stream.ReadExactlyAsync(json, token);

        return Encoding.UTF8.GetString(json);
    }

    private static byte[] VarInt(int value)
    {
        var bytes = new List<byte>();

        for (var rest = (uint)value; ; rest >>= 7)
        {
            if (rest < 128)
                return [.. bytes, (byte)rest];

            bytes.Add((byte)(rest | 128));
        }
    }

    private static async Task<int> ReadVarIntAsync(Stream stream, CancellationToken token)
    {
        var value = 0;
        var next = new byte[1];

        for (var shift = 0; shift < 35; shift += 7)
        {
            await stream.ReadExactlyAsync(next, token);
            value |= (next[0] & 127) << shift;

            if (next[0] < 128)
                return value;
        }

        throw new InvalidDataException();
    }

    private static (string Host, int Port)? Redirect(string host)
    {
        if (DnsQuery($"_minecraft._tcp.{host}", ServiceRecord, 0, 0, out var records, 0) != 0)
            return null;

        try
        {
            for (var at = records; at != 0;)
            {
                var record = Marshal.PtrToStructure<DnsServiceRecord>(at);

                if (record.Type == ServiceRecord && Marshal.PtrToStringUni(record.Target) is { Length: > 0 } target)
                    return (target, record.Port);

                at = record.Next;
            }

            return null;
        }
        finally
        {
            DnsRecordListFree(records, 1);
        }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DnsQuery(string name, ushort type, uint options, nint extra, out nint records, nint reserved);

    [DllImport("dnsapi.dll", ExactSpelling = true)]
    private static extern void DnsRecordListFree(nint records, int freeType);

    [StructLayout(LayoutKind.Sequential)]
    private struct DnsServiceRecord
    {
        public nint Next;
        public nint Name;
        public ushort Type;
        public ushort DataLength;
        public uint Flags;
        public uint TimeToLive;
        public uint Reserved;
        public nint Target;
        public ushort Priority;
        public ushort Weight;
        public ushort Port;
    }
}
