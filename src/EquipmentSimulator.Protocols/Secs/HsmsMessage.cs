using System.Buffers.Binary;

namespace EquipmentSimulator.Protocols.Secs;

/// <summary>HSMS session message types (SEMI E37 SType).</summary>
public enum HsmsType : byte
{
    Data = 0,
    SelectReq = 1,
    SelectRsp = 2,
    DeselectReq = 3,
    DeselectRsp = 4,
    LinktestReq = 5,
    LinktestRsp = 6,
    RejectReq = 7,
    SeparateReq = 9
}

/// <summary>
/// One HSMS message: the 10-byte header (session id, W-bit + stream,
/// function, PType, SType, system bytes) plus an optional SECS-II body.
/// On the wire it is preceded by a 4-byte big-endian length.
/// </summary>
public sealed record HsmsMessage(ushort SessionId, byte Stream, byte Function, bool ReplyExpected, HsmsType Type, uint SystemBytes, SecsItem? Body)
{
    public static HsmsMessage Data(byte stream, byte function, bool wbit, uint systemBytes, SecsItem? body, ushort sessionId = 0) =>
        new(sessionId, stream, function, wbit, HsmsType.Data, systemBytes, body);

    public static HsmsMessage Control(HsmsType type, uint systemBytes, byte statusByte = 0) =>
        new(0xFFFF, 0, statusByte, false, type, systemBytes, null);

    public string Name => Type == HsmsType.Data ? $"S{Stream}F{Function}" : Type.ToString();

    public byte[] Encode()
    {
        var body = Body?.Encode() ?? Array.Empty<byte>();
        var frame = new byte[4 + 10 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)(10 + body.Length));
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), SessionId);
        frame[6] = (byte)((ReplyExpected ? 0x80 : 0) | (Stream & 0x7F));
        frame[7] = Function;
        frame[8] = 0; // PType 0 = SECS-II
        frame[9] = (byte)Type;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(10), SystemBytes);
        body.CopyTo(frame, 14);
        return frame;
    }

    /// <summary>Decodes header + body (the bytes after the 4-byte length prefix).</summary>
    public static HsmsMessage Decode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 10)
        {
            throw new InvalidDataException("HSMS message shorter than its 10-byte header.");
        }

        var body = payload.Length > 10 ? SecsItem.Decode(payload[10..]) : null;
        return new HsmsMessage(
            BinaryPrimitives.ReadUInt16BigEndian(payload),
            (byte)(payload[2] & 0x7F),
            payload[3],
            (payload[2] & 0x80) != 0,
            (HsmsType)payload[5],
            BinaryPrimitives.ReadUInt32BigEndian(payload[6..]),
            body);
    }

    /// <summary>Reads one length-prefixed message; returns null on a clean end of stream.</summary>
    public static async Task<HsmsMessage?> ReadAsync(Stream stream, CancellationToken ct, int maxLength = 1 << 20)
    {
        var lengthBuffer = new byte[4];
        if (!await ReadExactAsync(stream, lengthBuffer, ct).ConfigureAwait(false))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(lengthBuffer);
        if (length < 10 || length > maxLength)
        {
            throw new InvalidDataException($"HSMS length {length} out of range.");
        }

        var payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
        {
            throw new EndOfStreamException("Connection closed mid-message.");
        }

        return Decode(payload);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return read == 0 ? false : throw new EndOfStreamException("Connection closed mid-message.");
            }

            read += n;
        }

        return true;
    }
}
