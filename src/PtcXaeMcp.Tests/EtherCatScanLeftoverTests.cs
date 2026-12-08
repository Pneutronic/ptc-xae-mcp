using PtcXaeMcp.WinForms.TwinCat;
using Xunit;

namespace PtcXaeMcp.Tests;

public sealed class EtherCatScanLeftoverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "scanleft_" + Guid.NewGuid().ToString("N"));

    public EtherCatScanLeftoverTests() => Directory.CreateDirectory(Path.Combine(_dir, "_Config", "IO"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Delete_RemovesTheTemporaryDeviceFolderAndLeavesTheRest()
    {
        string io = Path.Combine(_dir, "_Config", "IO");
        Directory.CreateDirectory(Path.Combine(io, "PtcScanTmp_ab12cd34"));
        File.WriteAllText(Path.Combine(io, "PtcScanTmp_ab12cd34", "x.xti"), "x");
        File.WriteAllText(Path.Combine(io, "PtcScanTmp_ab12cd34.xti"), "x");
        Directory.CreateDirectory(Path.Combine(io, "Device 1"));
        Assert.Null(EtherCatScanLeftovers.Delete(_dir, "PtcScanTmp_ab12cd34"));
        Assert.False(Directory.Exists(Path.Combine(io, "PtcScanTmp_ab12cd34")));
        Assert.False(File.Exists(Path.Combine(io, "PtcScanTmp_ab12cd34.xti")));
        Assert.True(Directory.Exists(Path.Combine(io, "Device 1")));
    }

    [Fact]
    public void Delete_NeverTouchesAFolderThatIsNotATemporaryScanDevice()
    {
        string io = Path.Combine(_dir, "_Config", "IO");
        Directory.CreateDirectory(Path.Combine(io, "Device 1"));
        Assert.Null(EtherCatScanLeftovers.Delete(_dir, "Device 1"));
        Assert.True(Directory.Exists(Path.Combine(io, "Device 1")));
    }

    [Fact]
    public void Delete_WithoutAProjectFolder_IsANoOp() => Assert.Null(EtherCatScanLeftovers.Delete(null, "PtcScanTmp_x"));

    [Fact]
    public void Chain_LeavesOutTheCxEbusCouplerOnBothSides()
    {
        // Configured: no fixed address (passive); scanned: the scan reports the coupler with an address.
        var configured = EtherCatScanChain.From([
            new EtherCatProjectedSlave("p", "Box 0 (EK1200-5000)", 2, 1, 3, null, Passive: true),
            new EtherCatProjectedSlave("p", "Term 1 (EL1008)", 2, 10, 1, 1001)]);
        var scanned = EtherCatScanChain.From([
            new EtherCatProjectedSlave("p", "Box 1 (EK1200-5000)", 2, 1, 3, 1000),
            new EtherCatProjectedSlave("p", "Term 2 (EL1008)", 2, 10, 1, 1001)]);
        Assert.True(EtherCatScanComparer.Compare(configured, scanned).Identical);
    }
}
