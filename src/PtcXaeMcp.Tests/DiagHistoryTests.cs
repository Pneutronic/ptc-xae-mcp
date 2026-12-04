using System.Buffers.Binary;
using System.Xml;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>Diagnosis History 0x10F3: message decoding, ring buffer order, ESI texts, coordinator. Values invented.</summary>
public class DiagHistoryTests
{
    private static readonly Dictionary<int, string> Texts = new()
    {
        [0x15C1] = "SAFEIN-Module %d: Module Fault due to Fault Link",
        [0x8062] = "SAFEIN:Diagnosis Test: Feedback in Step2 active Channel is wrong. Module:0x%x / DiagChannel:0x%x",
        [0x0100] = "Value %u, text %s, signed %d",
    };

    // Parameter: UINT flags (kind << 12 | arg) + data.
    private static byte[] Param(int kind, int arg, byte[] data)
    {
        var b = new byte[2 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)((kind << 12) | arg));
        data.CopyTo(b, 2);
        return b;
    }

    private static byte[] U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); return b; }

    private static byte[] Message(int type, ushort textId, ulong timestamp, params byte[][] parameters)
    {
        var body = new List<byte>();
        var head = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(head, 0xE0000000u | textId);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(4), (ushort)((parameters.Length << 8) | type));
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(6), textId);
        BinaryPrimitives.WriteUInt64LittleEndian(head.AsSpan(8), timestamp);
        body.AddRange(head);
        foreach (var p in parameters) body.AddRange(p);
        while (body.Count < 32) body.Add(0);
        return [.. body];
    }

    [Fact]
    public void Decode_FillsUintParametersAsHexPaddedToTheirSize()
    {
        var data = Message(2, 0x8062, 0, Param(0, 0x06, U16(5)), Param(0, 0x06, U16(3)));
        var m = DiagMessageDecoder.Decode(6, data, Texts, null);
        Assert.Equal("error", m.Type);
        Assert.Equal("0x8062", m.TextId);
        Assert.Equal("SAFEIN:Diagnosis Test: Feedback in Step2 active Channel is wrong. Module:0x0005 / DiagChannel:0x0003", m.Text);
        Assert.Equal(2, m.Parameters.Count);
        Assert.Equal("UINT", m.Parameters[0].DataType);
        Assert.Null(m.Note);
    }

    [Fact]
    public void Decode_DecimalStringAndSignedParameters()
    {
        var data = Message(0, 0x0100, 0,
            Param(0, 0x07, BitConverter.GetBytes(70000u)), Param(2, 3, "abc"u8.ToArray()), Param(0, 0x03, U16(0xFFFE)));
        var m = DiagMessageDecoder.Decode(6, data, Texts, null);
        Assert.Equal("info", m.Type);
        Assert.Equal("Value 70000, text abc, signed -2", m.Text);
    }

    [Fact]
    public void Decode_TimestampIsSystemTimeSince2000()
    {
        ulong oneDayNs = 86_400UL * 1_000_000_000UL;
        var m = DiagMessageDecoder.Decode(6, Message(1, 0x15C1, oneDayNs, Param(0, 0x05, [1])), Texts, null);
        Assert.Equal("warning", m.Type);
        Assert.Equal("2000-01-02T00:00:00.0000000Z", m.Time);
        Assert.Equal("SAFEIN-Module 1: Module Fault due to Fault Link", m.Text);
    }

    [Fact]
    public void Decode_UnknownTextIdKeepsRawAndSaysSo()
    {
        var m = DiagMessageDecoder.Decode(6, Message(2, 0x7777, 0), Texts, null);
        Assert.Null(m.Text);
        Assert.Contains("0x7777", m.Note);
        Assert.Equal(64, m.Hex.Length);
    }

    [Fact]
    public void Decode_UnknownParameterTypeStopsDecodingWithNote()
    {
        var m = DiagMessageDecoder.Decode(6, Message(2, 0x15C1, 0, Param(0, 0x0F, [1]), Param(0, 0x05, [1])), Texts, null);
        Assert.Empty(m.Parameters);
        Assert.Contains("unknown or truncated", m.Note);
        Assert.Equal("SAFEIN-Module %d: Module Fault due to Fault Link", m.Text);
    }

    [Fact]
    public void Formatter_PlaceholderWithoutParameterStaysAndPercentEscapes()
    {
        Assert.Equal("100% at %d", DiagTextFormatter.Format("100%% at %d", [], Texts));
    }

    // ---- reader ----------------------------------------------------------------

    private sealed class FakeDiagSlave(int maximum, int newest, int newestAck) : IAdsRawReader
    {
        public Dictionary<int, byte[]> Slots { get; } = new();
        public (uint Code, string Name)? FailAll { get; init; }
        public HashSet<int> Failing { get; } = [];
        public List<int> ReadSubs { get; } = [];

        public AdsRawReadResult Read(uint indexGroup, uint indexOffset, int maxLength)
        {
            Assert.Equal(0xF302u, indexGroup);
            Assert.Equal(0x10F3u, indexOffset >> 16);
            int sub = (int)(indexOffset & 0xFFFF);
            ReadSubs.Add(sub);
            if (FailAll is { } f) return AdsRawReadResult.Failure(f.Code, f.Name);
            if (Failing.Contains(sub)) return AdsRawReadResult.Failure(0x0503, "DeviceInvalidOffset");
            return sub switch
            {
                1 => AdsRawReadResult.Success([(byte)maximum]),
                2 => AdsRawReadResult.Success([(byte)newest]),
                3 => AdsRawReadResult.Success([(byte)newestAck]),
                4 => AdsRawReadResult.Success([1]),
                5 => AdsRawReadResult.Success(U16(0x0010)),
                _ => AdsRawReadResult.Success(Slots.TryGetValue(sub, out var d) ? d : new byte[32]),
            };
        }
    }

    [Fact]
    public void Reader_WalksTheRingBufferNewestFirstAndMarksAcknowledged()
    {
        var slave = new FakeDiagSlave(maximum: 4, newest: 7, newestAck: 6);
        slave.Slots[6] = Message(2, 0x15C1, 300, Param(0, 0x05, [1]));
        slave.Slots[7] = Message(2, 0x15C1, 400, Param(0, 0x05, [2]));
        slave.Slots[9] = Message(2, 0x8062, 200, Param(0, 0x06, U16(5)), Param(0, 0x06, U16(1)));
        // slot 8 stays empty

        var r = new DiagHistoryReader(slave, Texts, "t").Read(null);

        Assert.Equal(4, r.MaximumMessages);
        Assert.Equal("0x0010", r.Flags);
        Assert.True(r.NewMessagesAvailable);
        Assert.Equal([7, 6, 9], r.Messages.Select(m => m.SubIndex));
        Assert.Equal([false, true, true], r.Messages.Select(m => m.Acknowledged ?? false));
        Assert.Equal(4, r.Read);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.Messages, m => m.Text is null);
    }

    [Fact]
    public void Reader_LimitStopsAfterThatManyMessages()
    {
        var slave = new FakeDiagSlave(maximum: 4, newest: 6, newestAck: 0);
        for (int s = 6; s <= 9; s++) slave.Slots[s] = Message(0, 0x15C1, (ulong)s, Param(0, 0x05, [1]));
        var r = new DiagHistoryReader(slave, Texts, "t").Read(2);
        Assert.Equal([6, 9], r.Messages.Select(m => m.SubIndex));
        Assert.All(r.Messages, m => Assert.Null(m.Acknowledged));
    }

    [Fact]
    public void Reader_NoNewestMessageMeansEmptyHistoryWithoutMessageReads()
    {
        var slave = new FakeDiagSlave(maximum: 50, newest: 0, newestAck: 0);
        var r = new DiagHistoryReader(slave, Texts, "t").Read(null);
        Assert.Empty(r.Messages);
        Assert.DoesNotContain(slave.ReadSubs, s => s >= 6);
    }

    [Fact]
    public void Reader_FailedMessageReadIsAnErrorEntry()
    {
        var slave = new FakeDiagSlave(maximum: 2, newest: 7, newestAck: 0);
        slave.Slots[6] = Message(2, 0x15C1, 1, Param(0, 0x05, [1]));
        slave.Failing.Add(7);
        var r = new DiagHistoryReader(slave, Texts, "t").Read(null);
        Assert.Single(r.Messages);
        Assert.Equal(7, Assert.Single(r.Errors).SubIndex);
    }

    [Fact]
    public void Reader_UnreachableSlaveThrows()
    {
        var slave = new FakeDiagSlave(4, 6, 0) { FailAll = (1861, "ClientSyncTimeout") };
        var ex = Assert.Throws<DiagHistoryUnreachableException>(() => new DiagHistoryReader(slave, Texts, "1.2.3.4.2.1:1005").Read(null));
        Assert.Contains("1.2.3.4.2.1:1005", ex.Message);
    }

    [Fact]
    public void Reader_SlaveWithout10F3Throws()
    {
        var slave = new FakeDiagSlave(4, 6, 0);
        slave.Failing.Add(1);
        var ex = Assert.Throws<InvalidOperationException>(() => new DiagHistoryReader(slave, Texts, "t").Read(null));
        Assert.Contains("0x10F3", ex.Message);
    }

    // ---- ESI -------------------------------------------------------------------

    private static XmlNode Device(string profile)
    {
        var doc = new XmlDocument();
        doc.LoadXml($"<Device><Type ProductCode=\"#x1\">X</Type><Profile>{profile}</Profile></Device>");
        return doc.DocumentElement!;
    }

    [Fact]
    public void EsiTexts_PreferEnglishAndParseHexIds()
    {
        var device = Device(
            "<Dictionary><Objects><Object><Index>#x10f3</Index></Object></Objects></Dictionary>" +
            "<DiagMessages><DiagMessage><TextId>#x15C1</TextId><MessageText LcId=\"1031\">Deutsch</MessageText>" +
            "<MessageText LcId=\"1033\">English %d</MessageText></DiagMessage></DiagMessages>");
        var texts = EsiDiagTexts.Parse(device);
        Assert.Equal("English %d", texts[0x15C1]);
        Assert.True(EsiDiagTexts.HasDiagHistory(device));
    }

    [Fact]
    public void EsiHasDiagHistory_FalseForDictionaryWithout10F3_NullWithoutDictionary()
    {
        Assert.False(EsiDiagTexts.HasDiagHistory(Device("<Dictionary><Objects><Object><Index>#x1000</Index></Object></Objects></Dictionary>")));
        Assert.Null(EsiDiagTexts.HasDiagHistory(Device("")));
    }

    // ---- coordinator -------------------------------------------------------------

    private const string Path = "TIID^Device 1 (EtherCAT)^Term 5 (EL1918)";

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("TIID", null, null)]
    [InlineData(Path, 256, null)]
    [InlineData(Path, -1, null)]
    [InlineData(Path, null, 50)]
    public void Coordinator_RejectsBadArgumentsWithoutReading(string? path, int? limit, int? timeoutMs)
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        string text = new DiagHistoryCoordinator(fake).Read(path, limit, timeoutMs);
        Assert.StartsWith("[Error]", text, StringComparison.Ordinal);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("ReadDiagHistory", StringComparison.Ordinal));
    }

    [Fact]
    public void Coordinator_PassesArgumentsAndListsMessages()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        var msg = DiagMessageDecoder.Decode(6, Message(2, 0x15C1, 0, Param(0, 0x05, [1])), Texts, false);
        fake.FakeDiagHistoryResult = new(Path, "EL1918", "1.2.3.4.2.1", 1005, 45, 6, 0, true, "0x0000", null, 1, [msg], []);

        string text = new DiagHistoryCoordinator(fake).Read(Path, 0, null);

        Assert.Equal($"ReadDiagHistory({Path},-,5000)", fake.CallLog.Single(c => c.StartsWith("ReadDiagHistory", StringComparison.Ordinal)));
        Assert.StartsWith("EL1918 at 1.2.3.4.2.1:1005: 1 diagnosis messages (newest first; 1 errors, 0 warnings, 1 not acknowledged)", text, StringComparison.Ordinal);
        Assert.Contains("error  (0x15C1) SAFEIN-Module 1: Module Fault due to Fault Link", text, StringComparison.Ordinal);
        Assert.Contains("Oldest error read: (0x15C1) SAFEIN-Module 1: Module Fault due to Fault Link.", text, StringComparison.Ordinal);
        Assert.Contains("\"textId\": \"0x15C1\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Coordinator_SessionFailureIsError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ReadDiagHistoryThrows = new InvalidOperationException("'EL1008' has no Diagnosis History") };
        Assert.Equal("[Error] 'EL1008' has no Diagnosis History", new DiagHistoryCoordinator(fake).Read(Path, null, null));
    }
}
