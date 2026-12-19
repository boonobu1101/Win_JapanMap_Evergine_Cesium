using System.Buffers.Binary;
using System.Text;

namespace Win_AirMap.Fr24Relay;

public static class Fr24LiveFeedParser
{
    private const ulong GroundVehicleIcon = 25;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static IReadOnlyList<Fr24RelayAircraft> ParseGrpcWebLiveFeed(byte[] bytes, DateTime capturedAt)
    {
        var aircraft = new List<Fr24RelayAircraft>();
        var offset = 0;

        while (offset < bytes.Length)
        {
            if (bytes.Length - offset < 5)
            {
                break;
            }

            var flag = bytes[offset];
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset + 1, 4));
            if (length > int.MaxValue || length > bytes.Length - offset - 5)
            {
                break;
            }

            var frameLength = (int)length;
            var payload = bytes.AsSpan(offset + 5, frameLength);
            var isTrailer = (flag & 0x80) != 0;
            var isCompressed = (flag & 0x01) != 0;
            if (!isTrailer && !isCompressed)
            {
                ParseFeedPayload(payload, capturedAt, aircraft);
            }

            offset += 5 + frameLength;
        }

        return aircraft;
    }

    private static void ParseFeedPayload(ReadOnlySpan<byte> payload, DateTime capturedAt, List<Fr24RelayAircraft> aircraft)
    {
        var offset = 0;
        while (offset < payload.Length)
        {
            if (!TryReadVarint(payload, ref offset, out var key))
            {
                return;
            }

            var fieldNumber = key >> 3;
            var wireType = (int)(key & 0x07);
            if (fieldNumber == 1 && wireType == 2 && TryReadLengthDelimited(payload, ref offset, out var item))
            {
                var parsed = ParseAircraft(item, capturedAt);
                if (parsed is not null)
                {
                    aircraft.Add(parsed);
                }

                continue;
            }

            if (!SkipField(payload, ref offset, wireType))
            {
                return;
            }
        }
    }

    private static Fr24RelayAircraft? ParseAircraft(ReadOnlySpan<byte> payload, DateTime capturedAt)
    {
        var offset = 0;
        ulong? fr24Id = null;
        double? lat = null;
        double? lon = null;
        double? track = null;
        double? altitude = null;
        double? speed = null;
        ulong? icon = null;
        string callsign = "";
        string flight = "";
        string origin = "";
        string destination = "";
        string? divertedTo = null;

        while (offset < payload.Length)
        {
            if (!TryReadVarint(payload, ref offset, out var key))
            {
                break;
            }

            var fieldNumber = key >> 3;
            var wireType = (int)(key & 0x07);
            switch (fieldNumber, wireType)
            {
                case (1, 0) when TryReadVarint(payload, ref offset, out var value):
                    fr24Id = value;
                    break;
                case (2, 5) when TryReadFixed32Float(payload, ref offset, out var value):
                    lat = value;
                    break;
                case (3, 5) when TryReadFixed32Float(payload, ref offset, out var value):
                    lon = value;
                    break;
                case (4, 0) when TryReadVarint(payload, ref offset, out var value):
                    track = value;
                    break;
                case (5, 0) when TryReadVarint(payload, ref offset, out var value):
                    altitude = value;
                    break;
                case (6, 0) when TryReadVarint(payload, ref offset, out var value):
                    speed = value;
                    break;
                case (7, 0) when TryReadVarint(payload, ref offset, out var value):
                    icon = value;
                    break;
                case (11, 2) when TryReadLengthDelimited(payload, ref offset, out var item):
                    callsign = TryDecodeString(item).Trim();
                    break;
                case (13, 2) when TryReadLengthDelimited(payload, ref offset, out var item):
                    (flight, origin, destination, divertedTo) = ParseFlightInfo(item);
                    break;
                default:
                    if (!SkipField(payload, ref offset, wireType))
                    {
                        return null;
                    }

                    break;
            }
        }

        if (lat is null || lon is null)
        {
            return null;
        }

        var aircraftKey = BuildKey(fr24Id, callsign, flight, lat.Value, lon.Value);
        return new Fr24RelayAircraft(
            aircraftKey,
            callsign,
            flight,
            lat.Value,
            lon.Value,
            altitude,
            speed,
            track,
            altitude is <= 50,
            capturedAt,
            capturedAt)
        {
            TypeCode = icon == GroundVehicleIcon ? "GRND" : null,
            OriginAirportCode = origin,
            DestinationAirportCode = destination,
            DivertedToAirportCode = divertedTo
        };
    }

    // ExtraFlightInfo.route (field 3) contains IATA origin/destination codes.
    // Schema reference: abc8747/fr24 src/fr24/proto/_common.proto.
    private static (string Flight, string Origin, string Destination, string? DivertedTo) ParseFlightInfo(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        string flight = "", origin = "", destination = "";
        string? divertedTo = null;
        while (offset < payload.Length)
        {
            if (!TryReadVarint(payload, ref offset, out var key))
            {
                break;
            }

            var fieldNumber = key >> 3;
            var wireType = (int)(key & 0x07);
            if (fieldNumber == 1 && wireType == 2 && TryReadLengthDelimited(payload, ref offset, out var item))
            {
                flight = TryDecodeString(item).Trim();
                continue;
            }
            if (fieldNumber == 3 && wireType == 2 && TryReadLengthDelimited(payload, ref offset, out var route))
            {
                (origin, destination, divertedTo) = ParseRoute(route);
                continue;
            }

            if (!SkipField(payload, ref offset, wireType))
            {
                break;
            }
        }

        return (flight, origin, destination, divertedTo);
    }

    private static (string Origin, string Destination, string DivertedTo) ParseRoute(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        string origin = "", destination = "", divertedTo = "";
        while (offset < payload.Length)
        {
            if (!TryReadVarint(payload, ref offset, out var key)) break;
            var field = key >> 3;
            var wire = (int)(key & 7);
            if (wire == 2 && field is >= 1 and <= 3 && TryReadLengthDelimited(payload, ref offset, out var code))
            {
                var value = TryDecodeString(code).Trim().ToUpperInvariant();
                if (field == 1) origin = value;
                else if (field == 2) destination = value;
                else divertedTo = value;
            }
            else if (!SkipField(payload, ref offset, wire)) break;
        }
        return (origin, destination, divertedTo);
    }

    private static string BuildKey(ulong? fr24Id, string callsign, string flight, double lat, double lon)
    {
        if (fr24Id is not null)
        {
            return "FR24:" + fr24Id.Value.ToString("X");
        }

        if (!string.IsNullOrWhiteSpace(callsign))
        {
            return "FR24:CS:" + NormalizeKey(callsign);
        }

        if (!string.IsNullOrWhiteSpace(flight))
        {
            return "FR24:FL:" + NormalizeKey(flight);
        }

        return $"FR24:POS:{lat:0.00000}:{lon:0.00000}";
    }

    private static string NormalizeKey(string value)
        => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static bool TryReadFixed32Float(ReadOnlySpan<byte> payload, ref int offset, out float value)
    {
        value = 0;
        if (payload.Length - offset < 4)
        {
            return false;
        }

        value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(payload[offset..(offset + 4)]));
        offset += 4;
        return true;
    }

    private static bool TryReadLengthDelimited(ReadOnlySpan<byte> payload, ref int offset, out ReadOnlySpan<byte> item)
    {
        item = default;
        if (!TryReadVarint(payload, ref offset, out var length) ||
            length > int.MaxValue ||
            length > (ulong)(payload.Length - offset))
        {
            return false;
        }

        item = payload.Slice(offset, (int)length);
        offset += (int)length;
        return true;
    }

    private static bool SkipField(ReadOnlySpan<byte> payload, ref int offset, int wireType)
    {
        switch (wireType)
        {
            case 0:
                return TryReadVarint(payload, ref offset, out _);
            case 1:
                offset += 8;
                return offset <= payload.Length;
            case 2:
                return TryReadLengthDelimited(payload, ref offset, out _);
            case 5:
                offset += 4;
                return offset <= payload.Length;
            default:
                return false;
        }
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> bytes, ref int offset, out ulong value)
    {
        value = 0;
        var shift = 0;

        while (offset < bytes.Length && shift <= 63)
        {
            var b = bytes[offset++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return true;
            }

            shift += 7;
        }

        return false;
    }

    private static string TryDecodeString(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch
        {
            return "";
        }
    }
}
