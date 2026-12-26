using System.Buffers.Binary;
using System.Text;

namespace Aura.Presence.Aion2;

public sealed record Aion2Self(string Name, int ServerId, int ClassId, int Level);

public sealed class Aion2Stream
{
    private const int MaxFrame = 1 << 20;
    private const int MaxEarly = 64;
    private const ushort Container = 0xffff;
    private const ushort SelfInfo = 0x3633;
    private const int SelfFlags = 5;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly Dictionary<uint, byte[]> _early = [];
    private byte[] _buffer = [];
    private bool _synced;
    private uint _next;

    public List<byte[]> Feed(uint sequence, ReadOnlySpan<byte> payload)
    {
        var packets = new List<byte[]>();

        if (_synced && Ahead(sequence) > 0)
        {
            _early[sequence] = payload.ToArray();

            if (_early.Count <= MaxEarly)
                return packets;

            var waiting = _early.OrderBy(segment => Ahead(segment.Key)).ToList();
            Lose();

            foreach (var (at, segment) in waiting)
                packets.AddRange(Feed(at, segment));

            return packets;
        }

        Take(sequence, payload, packets);

        while (_synced && _early.Count > 0 && _early.Keys.MinBy(Ahead) is var first && Ahead(first) <= 0)
        {
            _early.Remove(first, out var early);
            Take(first, early, packets);
        }

        return packets;
    }

    private int Ahead(uint sequence) => (int)(sequence - _next);

    private void Lose()
    {
        _synced = false;
        _buffer = [];
        _early.Clear();
    }

    private void Take(uint sequence, ReadOnlySpan<byte> payload, List<byte[]> packets)
    {
        if (_synced)
        {
            var known = -Ahead(sequence);

            if (known >= payload.Length)
                return;

            payload = payload[known..];
        }
        else if (WholeFrames(payload))
        {
            _synced = true;
            _next = sequence;
        }
        else
            return;

        _next += (uint)payload.Length;
        _buffer = [.. _buffer, .. payload];
        var used = 0;

        while (true)
        {
            var (size, body) = Frame(_buffer.AsSpan(used));

            if (size == 0)
                break;

            if (size < 0)
            {
                Lose();
                return;
            }

            Unpack(_buffer.AsSpan(used, size), body, packets);
            used += size;
        }

        _buffer = _buffer[used..];
    }

    public static (int Size, int Body) Frame(ReadOnlySpan<byte> buffer)
    {
        var length = 0;
        var shift = 0;

        for (var at = 0; at < buffer.Length && at < 4; at++)
        {
            length |= (buffer[at] & 0x7f) << shift;
            shift += 7;

            if (buffer[at] < 0x80)
            {
                var size = length - 4 + at + 1;

                if (size < at + 3 || size > MaxFrame)
                    return (-1, 0);

                return size <= buffer.Length ? (size, at + 1) : (0, 0);
            }
        }

        return buffer.Length >= 4 ? (-1, 0) : (0, 0);
    }

    public static bool WholeFrames(ReadOnlySpan<byte> payload)
    {
        var used = 0;

        while (used < payload.Length)
        {
            var (size, _) = Frame(payload[used..]);

            if (size <= 0)
                return false;

            used += size;
        }

        return used == payload.Length && used > 0;
    }

    public static byte[]? Lz4(ReadOnlySpan<byte> source, int size)
    {
        if (size is <= 0 or > MaxFrame * 16)
            return null;

        var output = new byte[size];
        var written = 0;
        var at = 0;

        while (at < source.Length)
        {
            var token = source[at++];
            var literals = token >> 4;

            if (literals == 15 && !Extend(source, ref at, ref literals))
                return null;

            if (at + literals > source.Length || written + literals > size)
                return null;

            source.Slice(at, literals).CopyTo(output.AsSpan(written));
            at += literals;
            written += literals;

            if (at >= source.Length)
                break;

            if (at + 2 > source.Length)
                return null;

            var offset = source[at] | source[at + 1] << 8;
            at += 2;
            var match = token & 15;

            if (match == 15 && !Extend(source, ref at, ref match))
                return null;

            match += 4;

            if (offset == 0 || offset > written || written + match > size)
                return null;

            for (var copy = 0; copy < match; copy++, written++)
                output[written] = output[written - offset];
        }

        return written == size ? output : null;
    }

    private static void Unpack(ReadOnlySpan<byte> frame, int body, List<byte[]> packets)
    {
        if (frame.Length < body + 6 || BinaryPrimitives.ReadUInt16LittleEndian(frame[body..]) != Container)
        {
            packets.Add(frame.ToArray());
            return;
        }

        if (Lz4(frame[(body + 6)..], BinaryPrimitives.ReadInt32LittleEndian(frame[(body + 2)..])) is not { } inner || !WholeFrames(inner))
            return;

        for (var used = 0; used < inner.Length;)
        {
            var (size, _) = Frame(inner.AsSpan(used));
            packets.Add(inner[used..(used + size)]);
            used += size;
        }
    }

    private static bool Extend(ReadOnlySpan<byte> source, ref int at, ref int length)
    {
        while (at < source.Length)
        {
            var next = source[at++];
            length += next;

            if (next != 255)
                return true;
        }

        return false;
    }

    public static Aion2Self? Self(ReadOnlySpan<byte> packet)
    {
        var (size, at) = Frame(packet);

        if (size != packet.Length || BinaryPrimitives.ReadUInt16LittleEndian(packet[at..]) != SelfInfo)
            return null;

        at += 2;

        while (at < packet.Length && packet[at] >= 0x80)
            at++;

        at += 1 + SelfFlags;

        if (at >= packet.Length || packet[at] is 0 or > 48 || at + 1 + packet[at] + 11 > packet.Length)
            return null;

        try
        {
            var name = StrictUtf8.GetString(packet.Slice(at + 1, packet[at]));
            var after = packet[(at + 1 + packet[at])..];
            var level = BinaryPrimitives.ReadInt32LittleEndian(after[7..]);

            return name.All(char.IsLetterOrDigit) && level is > 0 and < 1000
                ? new Aion2Self(name, BinaryPrimitives.ReadUInt16LittleEndian(after), BinaryPrimitives.ReadInt32LittleEndian(after[2..]), level)
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
