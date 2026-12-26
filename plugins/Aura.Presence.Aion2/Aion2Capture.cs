using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Aura.Presence.Aion2;

public sealed unsafe partial class Aion2Capture
{
    private const int Snaplen = 65535;
    private const int TimeoutMs = 250;
    private const uint NetmaskUnknown = 0xffffffff;
    private const int WebPort = 443;

    private static readonly TimeSpan ConnectionRefresh = TimeSpan.FromSeconds(2);

    private readonly delegate* unmanaged<byte*, int, int, int, byte*, nint> _open;
    private readonly delegate* unmanaged<nint, BpfProgram*, byte*, int, uint, int> _compile;
    private readonly delegate* unmanaged<nint, BpfProgram*, int> _setFilter;
    private readonly delegate* unmanaged<BpfProgram*, void> _freeCode;
    private readonly delegate* unmanaged<nint, nint*, byte**, int> _next;
    private readonly delegate* unmanaged<nint, int> _datalink;
    private readonly delegate* unmanaged<nint, void> _close;
    private readonly delegate* unmanaged<nint, byte*> _error;

    private Aion2Capture(nint library)
    {
        _open = (delegate* unmanaged<byte*, int, int, int, byte*, nint>)NativeLibrary.GetExport(library, "pcap_open_live");
        _compile = (delegate* unmanaged<nint, BpfProgram*, byte*, int, uint, int>)NativeLibrary.GetExport(library, "pcap_compile");
        _setFilter = (delegate* unmanaged<nint, BpfProgram*, int>)NativeLibrary.GetExport(library, "pcap_setfilter");
        _freeCode = (delegate* unmanaged<BpfProgram*, void>)NativeLibrary.GetExport(library, "pcap_freecode");
        _next = (delegate* unmanaged<nint, nint*, byte**, int>)NativeLibrary.GetExport(library, "pcap_next_ex");
        _datalink = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "pcap_datalink");
        _close = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(library, "pcap_close");
        _error = (delegate* unmanaged<nint, byte*>)NativeLibrary.GetExport(library, "pcap_geterr");
    }

    public static string LibraryPath => Path.Combine(Environment.SystemDirectory, "Npcap", "wpcap.dll");

    public string? Problem { get; private set; }

    public static Aion2Capture? Load() => Load(LibraryPath);

    public static Aion2Capture? Load(string path) =>
        File.Exists(path) &&
        NativeLibrary.TryLoad(path, typeof(Aion2Capture).Assembly, DllImportSearchPath.UseDllDirectoryForDependencies, out var library)
            ? new Aion2Capture(library)
            : null;

    public void Run(string processName, Action<int, uint, ReadOnlyMemory<byte>> received, Action<string> note, CancellationToken token)
    {
        nint handle = 0;
        HashSet<int> ports = [];
        IPAddress? local = null;
        var refreshAt = DateTime.MinValue;

        try
        {
            while (!token.IsCancellationRequested)
            {
                if (DateTime.UtcNow >= refreshAt)
                {
                    refreshAt = DateTime.UtcNow + ConnectionRefresh;
                    var connections = Connections(ProcessIds(processName));
                    var now = connections.Select(connection => connection.RemotePort).ToHashSet();
                    var address = connections.Count > 0 ? connections[0].Local : null;

                    if (address is not null && !Equals(address, local))
                    {
                        Close(ref handle);
                        local = address;
                        ports = [];
                        handle = Open(address, note);

                        if (handle == 0)
                            local = null;
                    }

                    if (handle != 0 && now.Count > 0 && !now.SetEquals(ports))
                    {
                        ports = now;

                        if (!Filter(handle, $"tcp and ({string.Join(" or ", ports.Order().Select(port => $"src port {port}"))})"))
                        {
                            note($"Npcap couldn't filter the game's traffic: {Marshal.PtrToStringUTF8((nint)_error(handle))}");
                            Close(ref handle);
                            local = null;
                        }
                    }
                }

                if (handle == 0 || ports.Count == 0)
                {
                    token.WaitHandle.WaitOne(TimeoutMs);
                    continue;
                }

                nint header;
                byte* data;
                var result = _next(handle, &header, &data);

                if (result == 0)
                    continue;

                if (result < 0)
                {
                    note($"Capture stopped: {Marshal.PtrToStringUTF8((nint)_error(handle))}");
                    Close(ref handle);
                    local = null;
                    continue;
                }

                var packet = new ReadOnlySpan<byte>(data, (int)*(uint*)(header + 8));

                if (Payload(packet, _datalink(handle)) is { } found && !found.Payload.IsEmpty && ports.Contains(found.SourcePort))
                    received(found.DestinationPort, found.Sequence, found.Payload);
            }
        }
        finally
        {
            Close(ref handle);
        }
    }

    public static (int SourcePort, int DestinationPort, uint Sequence, ReadOnlyMemory<byte> Payload)? Payload(ReadOnlySpan<byte> packet, int linkType)
    {
        var ip = linkType switch
        {
            1 when packet.Length >= 14 => BinaryPrimitives.ReadUInt16BigEndian(packet[12..]) switch
            {
                0x0800 => 14,
                0x8100 when packet.Length >= 18 && BinaryPrimitives.ReadUInt16BigEndian(packet[16..]) == 0x0800 => 18,
                _ => -1
            },
            0 or 108 => 4,
            12 or 101 => 0,
            _ => -1
        };

        if (ip < 0 || packet.Length < ip + 20 || packet[ip] >> 4 != 4 || packet[ip + 9] != 6)
            return null;

        var ipLength = (packet[ip] & 0x0f) * 4;
        var total = Math.Min(packet.Length - ip, BinaryPrimitives.ReadUInt16BigEndian(packet[(ip + 2)..]));
        var tcp = ip + ipLength;

        if (total < ipLength + 20 || packet.Length < tcp + 20)
            return null;

        var tcpLength = (packet[tcp + 12] >> 4) * 4;
        var payloadStart = tcp + tcpLength;
        var payloadEnd = ip + total;

        return payloadStart > payloadEnd
            ? null
            : (BinaryPrimitives.ReadUInt16BigEndian(packet[tcp..]), BinaryPrimitives.ReadUInt16BigEndian(packet[(tcp + 2)..]), BinaryPrimitives.ReadUInt32BigEndian(packet[(tcp + 4)..]),
                packet[payloadStart..payloadEnd].ToArray());
    }

    public static HashSet<int> ProcessIds(string processName)
    {
        var ids = new HashSet<int>();

        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
                ids.Add(process.Id);
        }

        return ids;
    }

    public static IReadOnlyList<(IPAddress Local, int RemotePort)> Connections(IReadOnlySet<int> processIds)
    {
        var size = 0;
        GetExtendedTcpTable(0, ref size, false, 2, 5, 0);
        var buffer = Marshal.AllocHGlobal(size + 4096);

        try
        {
            size += 4096;

            if (GetExtendedTcpTable(buffer, ref size, false, 2, 5, 0) != 0)
                return [];

            var rows = Marshal.ReadInt32(buffer);
            var found = new List<(IPAddress, int)>();

            for (var row = 0; row < rows; row++)
            {
                var at = buffer + 4 + row * 24;
                var state = Marshal.ReadInt32(at);
                var remote = new IPAddress((uint)Marshal.ReadInt32(at + 12));
                var remotePort = Port(Marshal.ReadInt32(at + 16));

                if (state == 5 && remotePort != WebPort && processIds.Contains(Marshal.ReadInt32(at + 20)) && !IPAddress.IsLoopback(remote))
                    found.Add((new IPAddress((uint)Marshal.ReadInt32(at + 4)), remotePort));
            }

            return found;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private nint Open(IPAddress local, Action<string> note)
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(nic =>
            nic.GetIPProperties().UnicastAddresses.Any(address => address.Address.AddressFamily == AddressFamily.InterNetwork && address.Address.Equals(local)));

        if (adapter is null)
        {
            note($"No network adapter has the game's address {local}.");
            return 0;
        }

        var error = stackalloc byte[512];
        nint handle;

        fixed (byte* device = Encoding.UTF8.GetBytes($@"\Device\NPF_{adapter.Id}" + "\0"))
            handle = _open(device, Snaplen, 0, TimeoutMs, error);

        if (handle != 0)
            note($"Capturing the game's traffic on {adapter.Name}.");
        else if (Problem is null)
            note($"Npcap couldn't open {adapter.Name}: {Marshal.PtrToStringUTF8((nint)error)}");

        Problem = handle == 0 ? "Aura can't use Npcap; install it again with the default options." : null;

        return handle;
    }

    private bool Filter(nint handle, string filter)
    {
        BpfProgram program;

        fixed (byte* text = Encoding.UTF8.GetBytes(filter + "\0"))
        {
            if (_compile(handle, &program, text, 1, NetmaskUnknown) != 0)
                return false;
        }

        var set = _setFilter(handle, &program) == 0;
        _freeCode(&program);

        return set;
    }

    private void Close(ref nint handle)
    {
        if (handle != 0)
            _close(handle);

        handle = 0;
    }

    private static int Port(int raw) => ((raw & 0xff) << 8) | ((raw >> 8) & 0xff);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct BpfProgram
    {
        public uint Length;
        public nint Instructions;
    }
}
