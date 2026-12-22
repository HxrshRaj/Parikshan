using System.Buffers.Binary;
using System.Text;

namespace EquipmentSimulator.Protocols.Secs;

/// <summary>SECS-II item format codes (SEMI E5, section 9), as the 6-bit code.</summary>
public enum SecsFormat : byte
{
    List = 0x00,
    Binary = 0x08,
    Boolean = 0x09,
    Ascii = 0x10,
    I4 = 0x1C,
    F8 = 0x20,
    U1 = 0x29,
    U2 = 0x2A,
    U4 = 0x2C
}

/// <summary>
/// One SECS-II data item: a list of items or a typed array. Supports the
/// subset of SEMI E5 formats this simulator uses (L, B, BOOLEAN, A, I4, F8,
/// U1, U2, U4). Big-endian on the wire, 1 to 3 length bytes.
/// </summary>
public sealed class SecsItem
{
    private SecsItem(SecsFormat format, IReadOnlyList<SecsItem>? items, byte[]? raw)
    {
        Format = format;
        Items = items ?? Array.Empty<SecsItem>();
        Raw = raw ?? Array.Empty<byte>();
    }

    public SecsFormat Format { get; }

    /// <summary>Children, for a list item.</summary>
    public IReadOnlyList<SecsItem> Items { get; }

    /// <summary>Encoded value bytes, for a non-list item.</summary>
    public byte[] Raw { get; }

    public static SecsItem L(params SecsItem[] items) => new(SecsFormat.List, items, null);

    public static SecsItem A(string value) => new(SecsFormat.Ascii, null, Encoding.ASCII.GetBytes(value));

    public static SecsItem B(params byte[] value) => new(SecsFormat.Binary, null, value);

    public static SecsItem Bool(bool value) => new(SecsFormat.Boolean, null, new[] { value ? (byte)1 : (byte)0 });

    public static SecsItem U1(byte value) => new(SecsFormat.U1, null, new[] { value });

    public static SecsItem U2(ushort value)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, value);
        return new SecsItem(SecsFormat.U2, null, b);
    }

    public static SecsItem U4(uint value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, value);
        return new SecsItem(SecsFormat.U4, null, b);
    }

    public static SecsItem I4(int value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, value);
        return new SecsItem(SecsFormat.I4, null, b);
    }

    public static SecsItem F8(double value)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(b, value);
        return new SecsItem(SecsFormat.F8, null, b);
    }

    public string GetString() => Format == SecsFormat.Ascii ? Encoding.ASCII.GetString(Raw) : throw Mismatch(SecsFormat.Ascii);

    public uint GetU4() => Format == SecsFormat.U4 && Raw.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(Raw) : throw Mismatch(SecsFormat.U4);

    public int GetI4() => Format == SecsFormat.I4 && Raw.Length >= 4 ? BinaryPrimitives.ReadInt32BigEndian(Raw) : throw Mismatch(SecsFormat.I4);

    public double GetF8() => Format == SecsFormat.F8 && Raw.Length >= 8 ? BinaryPrimitives.ReadDoubleBigEndian(Raw) : throw Mismatch(SecsFormat.F8);

    public bool GetBool() => Format == SecsFormat.Boolean && Raw.Length >= 1 ? Raw[0] != 0 : throw Mismatch(SecsFormat.Boolean);

    public byte GetFirstByte() => Format is SecsFormat.Binary or SecsFormat.U1 && Raw.Length >= 1 ? Raw[0] : throw Mismatch(SecsFormat.Binary);

    private InvalidDataException Mismatch(SecsFormat wanted) => new($"Expected SECS-II {wanted} item, got {Format} ({Raw.Length} bytes).");

    /// <summary>Encodes this item (and its children) to SECS-II wire bytes.</summary>
    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        Write(ms);
        return ms.ToArray();
    }

    private void Write(Stream s)
    {
        var length = Format == SecsFormat.List ? Items.Count : Raw.Length;
        var lengthBytes = length <= 0xFF ? 1 : length <= 0xFFFF ? 2 : 3;
        if (length > 0xFFFFFF)
        {
            throw new InvalidDataException("SECS-II item length exceeds 3 length bytes.");
        }

        s.WriteByte((byte)(((byte)Format << 2) | lengthBytes));
        for (var i = lengthBytes - 1; i >= 0; i--)
        {
            s.WriteByte((byte)(length >> (8 * i)));
        }

        if (Format == SecsFormat.List)
        {
            foreach (var child in Items)
            {
                child.Write(s);
            }
        }
        else
        {
            s.Write(Raw);
        }
    }

    /// <summary>Decodes exactly one item from the buffer; trailing bytes are an error.</summary>
    public static SecsItem Decode(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        var item = Read(data, ref offset, depth: 0);
        if (offset != data.Length)
        {
            throw new InvalidDataException($"{data.Length - offset} trailing byte(s) after SECS-II item.");
        }

        return item;
    }

    private static SecsItem Read(ReadOnlySpan<byte> data, ref int offset, int depth)
    {
        if (depth > 32)
        {
            throw new InvalidDataException("SECS-II list nesting too deep.");
        }

        if (offset >= data.Length)
        {
            throw new InvalidDataException("Truncated SECS-II item header.");
        }

        var header = data[offset++];
        var lengthBytes = header & 0x03;
        var format = (SecsFormat)(header >> 2);
        if (lengthBytes == 0 || offset + lengthBytes > data.Length)
        {
            throw new InvalidDataException("Invalid SECS-II length bytes.");
        }

        var length = 0;
        for (var i = 0; i < lengthBytes; i++)
        {
            length = (length << 8) | data[offset++];
        }

        if (format == SecsFormat.List)
        {
            var children = new List<SecsItem>(Math.Min(length, 256));
            for (var i = 0; i < length; i++)
            {
                children.Add(Read(data, ref offset, depth + 1));
            }

            return new SecsItem(SecsFormat.List, children, null);
        }

        if (!Enum.IsDefined(format))
        {
            throw new InvalidDataException($"Unsupported SECS-II format code 0x{(byte)format:X2}.");
        }

        if (offset + length > data.Length)
        {
            throw new InvalidDataException("Truncated SECS-II item body.");
        }

        var raw = data.Slice(offset, length).ToArray();
        offset += length;
        return new SecsItem(format, null, raw);
    }

    public override string ToString() => Format switch
    {
        SecsFormat.List => $"<L[{Items.Count}] {string.Join(" ", Items)}>",
        SecsFormat.Ascii => $"<A \"{GetString()}\">",
        _ => $"<{Format} {Convert.ToHexString(Raw)}>"
    };
}
