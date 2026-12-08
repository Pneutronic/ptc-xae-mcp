using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;
using Xunit;

namespace PtcXaeMcp.Tests;

public class CoeObjectReadTests
{
    private sealed class FakeReader(Func<uint, AdsRawReadResult> answer) : IAdsRawReader
    {
        public List<(uint Offset, int Max)> Calls { get; } = [];
        public AdsRawReadResult Read(uint indexGroup, uint indexOffset, int maxLength)
        {
            Assert.Equal(0xF302u, indexGroup);
            Calls.Add((indexOffset, maxLength));
            return answer(indexOffset);
        }
    }

    private static CoeSubIndex Sub(string n, string type, int bits) => new(n, "S" + n, type, bits, null, null, "ro", false);

    [Theory]
    [InlineData("BOOL", new byte[] { 1 }, true)]
    [InlineData("USINT", new byte[] { 200 }, (byte)200)]
    [InlineData("SINT", new byte[] { 0xFF }, (sbyte)-1)]
    [InlineData("UINT", new byte[] { 0x34, 0x12 }, (ushort)0x1234)]
    [InlineData("INT", new byte[] { 0xFF, 0xFF }, (short)-1)]
    [InlineData("UDINT", new byte[] { 1, 0, 0, 0 }, 1u)]
    [InlineData("DINT", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, -1)]
    [InlineData("ULINT", new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }, 1UL)]
    [InlineData("LINT", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, -1L)]
    [InlineData("BIT2", new byte[] { 0xFF }, 3)]
    [InlineData("STRING(8)", new byte[] { 0x41, 0x42, 0, 0x43 }, "AB")]
    public void Decoder_UsesTheEsiTypeAndLittleEndian(string type, byte[] data, object expected) =>
        Assert.Equal(expected, CoeValueDecoder.Decode(type, data));

    [Theory]
    [InlineData("UINT", new byte[] { 1 })]
    [InlineData("SOMETHING", new byte[] { 1, 2 })]
    [InlineData(null, new byte[] { 1 })]
    public void Decoder_ReturnsNullWhenItCannotDecode(string? type, byte[] data) =>
        Assert.Null(CoeValueDecoder.Decode(type, data));

    [Fact]
    public void Read_UsesTheSizeFromTheEsi_NotALargerOne()
    {
        var reader = new FakeReader(_ => AdsRawReadResult.Success([6]));
        var values = new CoeObjectReader(reader, "t").Read(0xF188, [Sub("01", "USINT", 8), Sub("02", "BOOL", 1)], null);
        Assert.Equal(2, values.Count);
        Assert.All(reader.Calls, c => Assert.Equal(1, c.Max));
        Assert.Equal(0xF188_0001u, reader.Calls[0].Offset);
        Assert.Equal("06", values[0].Hex);
        Assert.Equal((byte)6, values[0].Value);
    }

    [Fact]
    public void Read_WithoutEsi_ReadsSubIndexZeroThenTheCount()
    {
        var reader = new FakeReader(o => (o & 0xFF) == 0 ? AdsRawReadResult.Success([2]) : AdsRawReadResult.Success([0x10, 0x00]));
        var values = new CoeObjectReader(reader, "t").Read(0x1234, [], null);
        Assert.Equal([0, 1, 2], values.Select(v => v.SubIndex));
        Assert.All(values, v => Assert.Null(v.Value));
        Assert.Equal("1000", values[1].Hex);
    }

    [Fact]
    public void Read_OneFailingSubIndex_IsPartOfTheResult()
    {
        var reader = new FakeReader(o => (o & 0xFF) == 2 ? AdsRawReadResult.Failure(1794, "DeviceInvalidOffset") : AdsRawReadResult.Success([1]));
        var values = new CoeObjectReader(reader, "t").Read(0xF190, [], [1, 2]);
        Assert.Null(values[0].AdsError);
        Assert.Equal(1794u, values[1].AdsError);
        Assert.Equal("DeviceInvalidOffset", values[1].AdsErrorName);
    }

    [Fact]
    public void Read_ASlaveThatDoesNotAnswer_IsAnError()
    {
        var reader = new FakeReader(_ => AdsRawReadResult.Failure(1861, "ClientSyncTimeout"));
        var ex = Assert.Throws<InvalidOperationException>(() => new CoeObjectReader(reader, "10.0.0.1.2.1:1002").Read(0xF188, [], [1]));
        Assert.Contains("10.0.0.1.2.1:1002", ex.Message);
    }

    [Theory]
    [InlineData("0xF188", 0xF188)]
    [InlineData("f188", 0xF188)]
    [InlineData("4488", 4488)]
    [InlineData("0x10000", null)]
    [InlineData("zz", null)]
    [InlineData("", null)]
    public void ParseIndex_AcceptsHexAndDecimal(string text, int? expected) => Assert.Equal(expected, CoeObjectCoordinator.ParseIndex(text));

    [Theory]
    [InlineData(null, "0xF188", null, "treePath is required")]
    [InlineData("TIID", "0xF188", null, "not the root")]
    [InlineData("TIID^D^B", "nope", null, "not a CoE index")]
    [InlineData("TIID^D^B", "0xF188", new int[] { }, "empty")]
    [InlineData("TIID^D^B", "0xF188", new int[] { 256 }, "out of range")]
    public void Coordinator_RefusesBadArguments(string? path, string index, int[]? subs, string reason)
    {
        var fake = new FakeTwinCatSession();
        string r = new CoeObjectCoordinator(fake).Read(path, index, subs, null);
        Assert.StartsWith("[Error]", r);
        Assert.Contains(reason, r);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("ReadCoeObject", StringComparison.Ordinal));
    }

    [Fact]
    public void Coordinator_ShowsTheValuesAndTheJson()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            SolutionOpen = true,
            FakeCoeObjectResult = new("TIID^D^B", "EL6910", "10.0.0.1.2.1", 1002, "0xF188", null,
                [new CoeObjectValue(1, "State", "USINT", 8, "06", (byte)6, null, null)]),
        };
        string r = new CoeObjectCoordinator(fake).Read("TIID^D^B", "F188", null, null);
        Assert.Contains("EL6910 at 10.0.0.1.2.1:1002: CoE 0xF188, 1 sub-index(es) read", r);
        Assert.Contains("0xF188:01  State  6 (0x06)", r);
        Assert.Contains("\"hex\": \"06\"", r);
        Assert.Contains("ReadCoeObject(TIID^D^B,F188,-,5000)", fake.CallLog);
    }
}
