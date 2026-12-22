using EquipmentSimulator.Protocols.Secs;

namespace EquipmentSimulator.UnitTests.Protocols;

public class SecsCodecTests
{
    [Fact]
    public void Encodes_known_SEMI_E5_header_bytes()
    {
        Assert.Equal(new byte[] { 0x01, 0x00 }, SecsItem.L().Encode());
        Assert.Equal(new byte[] { 0x41, 0x02, (byte)'O', (byte)'K' }, SecsItem.A("OK").Encode());
        Assert.Equal(new byte[] { 0x21, 0x01, 0x00 }, SecsItem.B(0).Encode());
        Assert.Equal(new byte[] { 0x25, 0x01, 0x01 }, SecsItem.Bool(true).Encode());
        Assert.Equal(new byte[] { 0xA5, 0x01, 0x07 }, SecsItem.U1(7).Encode());
        Assert.Equal(new byte[] { 0xA9, 0x02, 0x01, 0x02 }, SecsItem.U2(0x0102).Encode());
        Assert.Equal(new byte[] { 0xB1, 0x04, 0x00, 0x00, 0x03, 0xE8 }, SecsItem.U4(1000).Encode());
        Assert.Equal(new byte[] { 0x71, 0x04, 0xFF, 0xFF, 0xFF, 0xFF }, SecsItem.I4(-1).Encode());
        Assert.Equal(0x81, SecsItem.F8(1.5).Encode()[0]);
    }

    [Fact]
    public void Nested_list_round_trips_with_typed_getters()
    {
        var item = SecsItem.L(SecsItem.A("RUN"), SecsItem.L(SecsItem.L(SecsItem.A("RECIPEID"), SecsItem.A("ETCH"))), SecsItem.U4(42), SecsItem.I4(-5), SecsItem.F8(65.25), SecsItem.Bool(false), SecsItem.B(9), SecsItem.U1(3), SecsItem.U2(2));
        var back = SecsItem.Decode(item.Encode());

        Assert.Equal(SecsFormat.List, back.Format);
        Assert.Equal("RUN", back.Items[0].GetString());
        Assert.Equal("ETCH", back.Items[1].Items[0].Items[1].GetString());
        Assert.Equal(42u, back.Items[2].GetU4());
        Assert.Equal(-5, back.Items[3].GetI4());
        Assert.Equal(65.25, back.Items[4].GetF8());
        Assert.False(back.Items[5].GetBool());
        Assert.Equal(9, back.Items[6].GetFirstByte());
        Assert.Equal(3, back.Items[7].GetFirstByte());
        Assert.Equal(item.ToString(), back.ToString());
    }

    [Theory]
    [InlineData(300, 2)]
    [InlineData(70000, 3)]
    public void Long_items_use_more_length_bytes(int length, int lengthBytes)
    {
        var encoded = SecsItem.A(new string('x', length)).Encode();
        Assert.Equal(lengthBytes, encoded[0] & 0x03);
        Assert.Equal(length, SecsItem.Decode(encoded).GetString().Length);
    }

    [Fact]
    public void Typed_getters_reject_wrong_format()
    {
        var a = SecsItem.A("x");
        Assert.Throws<InvalidDataException>(() => a.GetU4());
        Assert.Throws<InvalidDataException>(() => a.GetI4());
        Assert.Throws<InvalidDataException>(() => a.GetF8());
        Assert.Throws<InvalidDataException>(() => a.GetBool());
        Assert.Throws<InvalidDataException>(() => a.GetFirstByte());
        Assert.Throws<InvalidDataException>(() => SecsItem.U4(1).GetString());
    }

    [Theory]
    [InlineData(new byte[0])]                     // empty
    [InlineData(new byte[] { 0x40 })]             // zero length bytes
    [InlineData(new byte[] { 0x42, 0x00 })]       // truncated length
    [InlineData(new byte[] { 0x41, 0x05, 0x41 })] // truncated body
    [InlineData(new byte[] { 0xF1, 0x00 })]       // unsupported format
    [InlineData(new byte[] { 0x41, 0x00, 0x00 })] // trailing bytes
    [InlineData(new byte[] { 0x01, 0x02, 0x01, 0x00 })] // list declares 2, has 1
    public void Malformed_input_is_rejected(byte[] data)
    {
        Assert.Throws<InvalidDataException>(() => SecsItem.Decode(data));
    }

    [Fact]
    public void Excessive_nesting_is_rejected()
    {
        var item = SecsItem.L();
        for (var i = 0; i < 40; i++)
        {
            item = SecsItem.L(item);
        }

        Assert.Throws<InvalidDataException>(() => SecsItem.Decode(item.Encode()));
    }

    [Fact]
    public void Hsms_data_message_header_layout()
    {
        var m = HsmsMessage.Data(1, 1, true, 0x01020304, null, sessionId: 7);
        var frame = m.Encode();
        Assert.Equal(new byte[] { 0, 0, 0, 10, 0, 7, 0x81, 1, 0, 0, 1, 2, 3, 4 }, frame);
        var back = HsmsMessage.Decode(frame.AsSpan(4));
        Assert.Equal(m, back);
        Assert.Equal("S1F1", back.Name);
    }

    [Fact]
    public void Hsms_control_message_and_body_round_trip()
    {
        var control = HsmsMessage.Control(HsmsType.SelectReq, 5);
        Assert.Equal("SelectReq", control.Name);
        Assert.Equal(HsmsType.SelectReq, HsmsMessage.Decode(control.Encode().AsSpan(4)).Type);

        var data = HsmsMessage.Data(2, 41, true, 9, SecsItem.L(SecsItem.A("ESTOP"), SecsItem.L()));
        var back = HsmsMessage.Decode(data.Encode().AsSpan(4));
        Assert.Equal("ESTOP", back.Body!.Items[0].GetString());
        Assert.Throws<InvalidDataException>(() => HsmsMessage.Decode(new byte[5]));
    }

    [Fact]
    public async Task ReadAsync_handles_end_of_stream_and_bad_lengths()
    {
        Assert.Null(await HsmsMessage.ReadAsync(new MemoryStream(), CancellationToken.None));

        var good = HsmsMessage.Data(1, 1, true, 1, SecsItem.L()).Encode();
        Assert.Equal("S1F1", (await HsmsMessage.ReadAsync(new MemoryStream(good), CancellationToken.None))!.Name);

        await Assert.ThrowsAsync<EndOfStreamException>(() => HsmsMessage.ReadAsync(new MemoryStream(good[..2]), CancellationToken.None));
        await Assert.ThrowsAsync<EndOfStreamException>(() => HsmsMessage.ReadAsync(new MemoryStream(good[..8]), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() => HsmsMessage.ReadAsync(new MemoryStream(new byte[] { 0, 0, 0, 3 }), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() => HsmsMessage.ReadAsync(new MemoryStream(new byte[] { 0x7F, 0, 0, 0 }), CancellationToken.None));
    }
}
