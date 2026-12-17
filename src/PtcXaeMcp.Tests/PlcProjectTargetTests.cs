using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>Issue #135: login to a named PLC project and its BootProjectAutostart.</summary>
public class PlcProjectTargetTests
{
    // Shape of ProduceXml(TIPC^Plc2^Plc2 Projekt), live on TC 3.1.4026.22 (shortened).
    private const string ProjectXml =
        "<TreeItem><ItemName>Plc2 Projekt</ItemName><IECProjectDef><OnlineSettings><LoggedIn>false</LoggedIn>" +
        "<PlcAppState>None</PlcAppState><PlcOpState>None</PlcOpState><OnlineAppInfo /><Commands><LoginCmd>false</LoginCmd>" +
        "<LogoutCmd>false</LogoutCmd></Commands></OnlineSettings></IECProjectDef></TreeItem>";

    [Fact]
    public void OnlineState_IsReadFromTheProjectsOnlineSettings()
    {
        var state = PlcProjectOnlineState.Parse(ProjectXml);
        Assert.False(state.LoggedIn);
        Assert.Equal("None", state.AppState);
        Assert.True(PlcProjectOnlineState.Parse(ProjectXml.Replace("<LoggedIn>false", "<LoggedIn>true", StringComparison.Ordinal)).LoggedIn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<TreeItem/>")]
    [InlineData("not xml")]
    public void OnlineState_Unreadable_IsUnknown_NotOffline(string? xml)
        => Assert.Null(PlcProjectOnlineState.Parse(xml).LoggedIn);

    [Fact]
    public void LoginXml_SetsOnlyTheLoginCommand()
    {
        Assert.Contains("<LoginCmd>true</LoginCmd>", PlcProjectOnlineState.LoginXml, StringComparison.Ordinal);
        Assert.DoesNotContain("Logout", PlcProjectOnlineState.LoginXml, StringComparison.Ordinal);
    }

    [Fact]
    public void AdsPort_IsParsedFromTheInstanceXml()
    {
        Assert.Equal(852, PlcProjectIdentity.ParseAdsPort("<TreeItem><PlcProjectDef><AdsPort>852</AdsPort></PlcProjectDef></TreeItem>"));
        Assert.Null(PlcProjectIdentity.ParseAdsPort("<TreeItem/>"));
    }

    [Fact]
    public void BootAutostart_Read_DoesNotChangeAnything()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.BootAutostart["Plc2"] = false;
        string text = new PlcControlCoordinator(fake).BootAutostart("Plc2", null);
        Assert.Contains("Autostart Boot Project of 'Plc2'", text, StringComparison.Ordinal);
        Assert.Contains("False", text, StringComparison.Ordinal);
        Assert.False(fake.BootAutostart["Plc2"]);
    }

    [Fact]
    public void BootAutostart_Set_ReportsTheChangeAndTheActivation()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.BootAutostart["Plc2"] = false;
        string text = new PlcControlCoordinator(fake).BootAutostart("Plc2", true);
        Assert.Contains("False → True", text, StringComparison.Ordinal);
        Assert.Contains("twincat_activate_config", text, StringComparison.Ordinal);
        Assert.True(fake.BootAutostart["Plc2"]);
    }

    [Fact]
    public void BootAutostart_NeedsAnOpenSolution()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new PlcControlCoordinator(fake).BootAutostart("Plc2", true));
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("PlcBootAutostart", StringComparison.Ordinal));
    }
}
