using PtcXaeMcp.WinForms.TwinCat;
using Xunit;

namespace PtcXaeMcp.Tests;

public class AdsPrimitiveArrayTests
{
    [Theory]
    [InlineData("BOOL", 1, "[true,false,true]", "[True,False,True]")]
    [InlineData("BOOL", 1, "[1,0,1]", "[True,False,True]")]
    [InlineData("BYTE", 1, "[0,127,255]", "[0,127,255]")]
    [InlineData("USINT", 1, "[0,1,255]", "[0,1,255]")]
    [InlineData("SINT", 1, "[-128,0,127]", "[-128,0,127]")]
    [InlineData("WORD", 2, "[0,1,65535]", "[0,1,65535]")]
    [InlineData("UINT", 2, "[0,1,65535]", "[0,1,65535]")]
    [InlineData("INT", 2, "[-32768,0,32767]", "[-32768,0,32767]")]
    [InlineData("DWORD", 4, "[0,1,4294967295]", "[0,1,4294967295]")]
    [InlineData("UDINT", 4, "[0,1,4294967295]", "[0,1,4294967295]")]
    [InlineData("DINT", 4, "[-2147483648,0,2147483647]", "[-2147483648,0,2147483647]")]
    [InlineData("LWORD", 8, "[0,1,18446744073709551615]", "[0,1,18446744073709551615]")]
    [InlineData("ULINT", 8, "[0,1,18446744073709551615]", "[0,1,18446744073709551615]")]
    [InlineData("LINT", 8, "[-9223372036854775808,0,9223372036854775807]", "[-9223372036854775808,0,9223372036854775807]")]
    [InlineData("REAL", 4, "[-1.5,0,3.25]", "[-1.5,0,3.25]")]
    [InlineData("LREAL", 8, "[-1.5,0,3.141592653589793]", "[-1.5,0,3.141592653589793]")]
    [InlineData("TIME", 4, "[0,1000,4294967295]", "[0,1000,4294967295]")]
    [InlineData("TOD", 4, "[0,1000]", "[0,1000]")]
    [InlineData("DATE", 4, "[0,86400]", "[0,86400]")]
    [InlineData("DT", 4, "[0,1700000000]", "[0,1700000000]")]
    [InlineData("LTIME", 8, "[0,1000000000]", "[0,1000000000]")]
    public void EveryElementType_RoundTripsAndHasTheRightSize(string element, int size, string json, string expected)
    {
        Assert.Equal(size, AdsPrimitiveArray.ElementSize(element));
        int count = System.Text.Json.JsonDocument.Parse(json).RootElement.GetArrayLength();
        byte[] raw = AdsPrimitiveArray.Encode(json, element, count);
        Assert.Equal(size * count, raw.Length);
        object[] decoded = AdsPrimitiveArray.Decode(raw, element, count);
        Assert.Equal(expected, "[" + string.Join(",", decoded.Select(Convert.ToString)) + "]");
        Assert.Null(AdsPrimitiveArray.Mismatch(raw, raw, element));
    }

    [Fact]
    public void Layout_IsLittleEndianAndOneByteBool()
    {
        Assert.Equal(new byte[] { 1, 0, 1 }, AdsPrimitiveArray.Encode("[true,false,true]", "BOOL", 3));
        Assert.Equal(new byte[] { 0x34, 0x12, 0xFF, 0xFF }, AdsPrimitiveArray.Encode("[4660,-1]", "INT", 2));
    }

    [Theory]
    [InlineData("ARRAY [1..6] OF BOOL", 6, "BOOL")]
    [InlineData("ARRAY[0..9] OF INT", 10, "INT")]
    [InlineData("ARRAY [-2..2] OF LREAL", 5, "LREAL")]
    public void TryParse_ReadsBoundsAndElement(string type, int count, string element)
    {
        Assert.True(AdsPrimitiveArray.TryParse(type, out int c, out string e));
        Assert.Equal(count, c);
        Assert.Equal(element, e);
    }

    [Theory]
    [InlineData("ARRAY [0..2] OF STRING")]
    [InlineData("ARRAY [0..1, 0..2] OF INT")]
    [InlineData("ARRAY [0..2] OF ST_Recipe")]
    [InlineData("ARRAY [0..2] OF E_State")]
    [InlineData("INT")]
    public void TryParse_RefusesWhatIsNotAOneDimensionalPrimitiveArray(string type) =>
        Assert.False(AdsPrimitiveArray.TryParse(type, out _, out _));

    [Theory]
    [InlineData("[1,2]", "BOOL", 3, "Expected 3 elements")]
    [InlineData("5", "INT", 1, "JSON array")]
    [InlineData("[1,", "INT", 2, "not valid JSON")]
    [InlineData("[256]", "BYTE", 1, "Element 0")]
    [InlineData("[-1]", "UINT", 1, "Element 0")]
    [InlineData("[32768]", "INT", 1, "Element 0")]
    [InlineData("[1.5]", "DINT", 1, "Element 0")]
    [InlineData("[\"a\"]", "INT", 1, "Element 0")]
    [InlineData("[2]", "BOOL", 1, "Element 0")]
    public void Encode_RefusesWithAReason(string json, string element, int count, string reason)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AdsPrimitiveArray.Encode(json, element, count));
        Assert.Contains(reason, ex.Message);
    }

    [Fact]
    public void Decode_ReportsNonFiniteFloatsAsStrings()
    {
        byte[] raw = BitConverter.GetBytes(float.NaN);
        Assert.Equal("NaN", AdsPrimitiveArray.Decode(raw, "REAL", 1)[0]);
    }

    [Fact]
    public void Mismatch_NamesTheFirstDifferingElement()
    {
        byte[] w = AdsPrimitiveArray.Encode("[true,true,true]", "BOOL", 3);
        byte[] b = AdsPrimitiveArray.Encode("[true,false,true]", "BOOL", 3);
        Assert.Equal("element 1: wrote True, read False", AdsPrimitiveArray.Mismatch(w, b, "BOOL"));
    }
}
