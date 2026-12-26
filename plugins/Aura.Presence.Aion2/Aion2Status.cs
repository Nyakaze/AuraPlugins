using System.Buffers.Binary;
using System.Buffers.Text;
using Aura.Presence.Sdk;

namespace Aura.Presence.Aion2;

public sealed class Aion2Status
{
    public const int PartySize = 5;

    private const ushort Gauge = 0x8d00;
    private const ushort Fighting = 0x8d21;
    private const ushort PartyJoined = 0x9200;
    private const ushort MemberJoined = 0x920d;
    private const ushort MemberMoved = 0x921c;
    private const ushort PartyLeft = 0x9213;
    private const ushort Disbanded = 0x921f;
    private const ushort ServerEntered = 0x9232;
    private const long Myself = 0;
    private const int LeaderAt = 9;
    private const int ForceSize = 20;
    private const int IdLength = 36;
    private const byte OwnGauge = 1;
    private const byte FlightGauge = 6;

    private static readonly TimeSpan GlideLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CombatHold = TimeSpan.FromSeconds(10);

    private readonly HashSet<int> _fighting = [];
    private readonly HashSet<long> _party = [];
    private bool _force;
    private int? _me;
    private int _flight;
    private DateTimeOffset? _fallingSince;
    private DateTimeOffset _fellAt;
    private DateTimeOffset _foughtAt;
    private string? _name;

    public void Read(ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        var (size, at) = Aion2Stream.Frame(packet);

        if (size != packet.Length)
            return;

        var data = packet[(at + 2)..];

        switch (BinaryPrimitives.ReadUInt16LittleEndian(packet[at..]))
        {
            case PartyJoined when data.Length >= LeaderAt + 8:
                _force = BinaryPrimitives.ReadInt64LittleEndian(data[LeaderAt..]) == 0;
                _party.Clear();
                _party.UnionWith(Members(data));
                break;
            case MemberJoined when _party.Count > 0:
                _party.UnionWith(Members(data));
                break;
            case MemberMoved when data.Length >= 8:
                if (_party.Count == 0)
                {
                    _force = false;
                    _party.Add(Myself);
                }

                _party.Add(BinaryPrimitives.ReadInt64LittleEndian(data));
                break;
            case PartyLeft or Disbanded or ServerEntered:
                _party.Clear();
                break;
            case Fighting when Entity(ref data) is { } entity && data.Length >= 2:
                if (data[1] != 0)
                    _fighting.Add(entity);
                else if (_fighting.Remove(entity) && entity == _me)
                    _foughtAt = now;
                break;
            case Gauge when Entity(ref data) is { } entity && data.Length >= 3 && data[0] == OwnGauge:
                _me = entity;

                if (data[1] == 1 && data[2] == FlightGauge && data.Length >= 7)
                    Fly(BinaryPrimitives.ReadInt32LittleEndian(data[3..]), now);
                break;
        }
    }

    public void Entered(string name)
    {
        if (_name is not null && name != _name)
            _party.Clear();

        _name = name;
        _fighting.Clear();
        _foughtAt = default;
        _fallingSince = null;
        _me = null;
    }

    public PresenceParty? Party =>
        _party.Count > 0 ? new PresenceParty(_party.Count, _force || _party.Count > PartySize ? ForceSize : PartySize) : null;

    public string? Text(DateTimeOffset now) =>
        _me is { } me && _fighting.Contains(me) || now - _foughtAt < CombatHold ? "In Combat"
        : _fallingSince is { } since && _fellAt - since >= GlideLimit && now - _fellAt < GlideLimit ? "Flying"
        : null;

    private void Fly(int left, DateTimeOffset now)
    {
        if (left < _flight)
        {
            _fallingSince ??= now;
            _fellAt = now;
        }
        else
            _fallingSince = null;

        _flight = left;
    }

    private static HashSet<long> Members(ReadOnlySpan<byte> data)
    {
        var members = new HashSet<long>();

        for (var at = 0; at + IdLength + 8 < data.Length; at++)
        {
            if (data[at] == IdLength && Utf8Parser.TryParse(data.Slice(at + 1, IdLength), out Guid _, out var used) && used == IdLength)
            {
                members.Add(BinaryPrimitives.ReadInt64LittleEndian(data[(at + 1 + IdLength)..]));
                at += IdLength;
            }
        }

        return members;
    }

    private static int? Entity(ref ReadOnlySpan<byte> data)
    {
        var value = 0;

        for (var at = 0; at < data.Length && at < 5; at++)
        {
            value |= (data[at] & 0x7f) << (7 * at);

            if (data[at] < 0x80)
            {
                data = data[(at + 1)..];
                return value;
            }
        }

        return null;
    }
}
