using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issue #154: the XAE's Simulation Mode of an I/O device is only in the saved project (SimulationMode="true" on the
/// Device element, in the .tsproj or in the device's .xti), so set_device_disabled reads it from there.
/// </summary>
public sealed class DeviceSimulationModeFileTests : IDisposable
{
    private readonly string _proj = Path.Combine(Path.GetTempPath(), "ptc-sim-" + Guid.NewGuid().ToString("N"));

    public DeviceSimulationModeFileTests() => Directory.CreateDirectory(_proj);

    public void Dispose()
    {
        try { Directory.Delete(_proj, recursive: true); } catch (IOException) { }
    }

    private string Tsproj(string io)
    {
        string path = Path.Combine(_proj, "Proj.tsproj");
        File.WriteAllText(path, $"<TcSmProject><Project><Io>{io}</Io></Project></TcSmProject>");
        return path;
    }

    private void Write(string relative, string content)
    {
        string path = Path.Combine(_proj, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Theory]
    [InlineData("TIID^Device 1 (EtherCAT)", "Device 1 (EtherCAT)")]
    [InlineData("tiid^Gerät 2", "Gerät 2")]
    [InlineData("TIID", null)]
    [InlineData("TIID^Device 1 (EtherCAT)^Box 1 (EK1100)", null)]
    [InlineData("TIRT^PlcTask", null)]
    [InlineData("TIID^", null)]
    public void TopLevelDeviceName_OnlyForDevicesDirectlyBelowTiid(string path, string? expected) =>
        Assert.Equal(expected, DeviceSimulationModeFile.TopLevelDeviceName(path));

    [Fact]
    public void Read_InlineDevice_SimulationModeTrue()
    {
        string tsproj = Tsproj(
            "<Device Id=\"1\" RemoteName=\"Device 1 (EtherCAT)\" SimulationMode=\"true\"><Name>Device 1 (EtherCAT)</Name></Device>" +
            "<Device Id=\"2\"><Name>Device 2</Name></Device>");

        Assert.True(DeviceSimulationModeFile.Read(tsproj, "Device 1 (EtherCAT)"));
        Assert.False(DeviceSimulationModeFile.Read(tsproj, "Device 2"));
    }

    [Fact]
    public void Read_IndependentXti_ReadsTheDeviceInTheXti()
    {
        string tsproj = Tsproj("<Device File=\"Device 1 (EtherCAT).xti\" Id=\"1\"/><Device File=\"Device 2.xti\" Id=\"2\"/>");
        Write(@"_Config\IO\Device 1 (EtherCAT).xti",
            "<TcSmItem><Device Id=\"1\" SimulationMode=\"true\"><Name>Device 1 (EtherCAT)</Name></Device></TcSmItem>");
        Write(@"_Config\IO\Device 2.xti", "<TcSmItem><Device Id=\"2\"><Name>Device 2</Name></Device></TcSmItem>");

        Assert.True(DeviceSimulationModeFile.Read(tsproj, "Device 1 (EtherCAT)"));
        Assert.False(DeviceSimulationModeFile.Read(tsproj, "Device 2"));
    }

    [Fact]
    public void Read_NameFromRemoteNameWhenNoNameElement()
    {
        string tsproj = Tsproj("<Device Id=\"1\" RemoteName=\"Device 1\" SimulationMode=\"true\"/>");

        Assert.True(DeviceSimulationModeFile.Read(tsproj, "Device 1"));
    }

    [Fact]
    public void Read_UnknownDeviceOrMissingFiles_IsNull()
    {
        string tsproj = Tsproj("<Device File=\"Missing.xti\" Id=\"1\"/><Device Id=\"2\"><Name>Device 2</Name></Device>");

        Assert.Null(DeviceSimulationModeFile.Read(tsproj, "Missing"));
        Assert.Null(DeviceSimulationModeFile.Read(tsproj, "Device 3"));
        Assert.Null(DeviceSimulationModeFile.Read(Path.Combine(_proj, "Nope.tsproj"), "Device 2"));
    }

    [Fact]
    public void Read_BrokenXml_IsNull()
    {
        string path = Path.Combine(_proj, "Broken.tsproj");
        File.WriteAllText(path, "<TcSmProject><Io>");

        Assert.Null(DeviceSimulationModeFile.Read(path, "Device 1"));
    }
}
