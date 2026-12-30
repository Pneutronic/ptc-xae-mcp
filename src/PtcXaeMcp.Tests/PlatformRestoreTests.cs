using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issue #83 (retest 4.5.1 on 4024.22): without a .suo the XAE opens a project saved for a 64-bit target with
/// 'TwinCAT RT (x86)', and a save then drops Target64Bit. twincat_open_project now sets 'TwinCAT RT (x64)' itself.
/// </summary>
public sealed class PlatformRestoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ptc-platform-" + Guid.NewGuid().ToString("N"));
    private readonly string _sln;

    public PlatformRestoreTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Proj"));
        _sln = Path.Combine(_root, "Proj.sln");
        File.WriteAllText(_sln, "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"Proj\", \"Proj\\Proj.tsproj\", \"{X}\"\r\nEndProject\r\n");
        File.WriteAllText(Path.Combine(_root, "Proj", "Proj.tsproj"),
            "<TcSmProject TcVersion=\"3.1.4026.22\"><Project Target64Bit=\"true\"/></TcSmProject>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static ProjectTargetInfo Info(string platform, bool? target64Bit) => new(platform, null, [], [], target64Bit);

    private Task<string> Open(FakeTwinCatSession fake) =>
        new LifecycleCoordinator(fake) { StaleGuard = new StaleBufferGuard(), PlatformRetryDelay = TimeSpan.Zero, RunningHosts = () => [] }.OpenProjectAsync(_sln, false, CancellationToken.None);

    [Theory]
    [InlineData("TwinCAT RT (x86)", true, "TwinCAT RT (x64)")]
    [InlineData("TwinCAT RT (x86)", false, null)]
    [InlineData("TwinCAT RT (x86)", null, null)]
    [InlineData("TwinCAT RT (x64)", true, null)]
    [InlineData("TwinCAT OS (x64)", true, null)]
    [InlineData("ARMV7-A", true, null)]
    public void PlatformToRestore_OnlyX86ForA64BitProject(string platform, bool? target64Bit, string? expected) =>
        Assert.Equal(expected, PlatformFit.PlatformToRestore(Info(platform, target64Bit)));

    [Fact]
    public async Task Open_X86ForA64BitProject_SetsX64AndSaysSo()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, FakeProjectTarget = Info("TwinCAT RT (x86)", true) };

        string result = await Open(fake);

        Assert.StartsWith("Opened ", result);
        Assert.Contains("SetActivePlatform(TwinCAT RT (x64))", fake.CallLog);
        Assert.Contains("Platform: TwinCAT RT (x64)", result);
        Assert.Contains("The XAE opened it with 'TwinCAT RT (x86)'", result);
        Assert.Contains("set to 'TwinCAT RT (x64)' (read back)", result);
        Assert.DoesNotContain("[Warn]", result);
    }

    [Fact]
    public async Task Open_PlatformChangeDoesNotLand_KeepsTheWarning()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            FakeProjectTarget = Info("TwinCAT RT (x86)", true),
            SetActivePlatformReadBack = "TwinCAT RT (x86)",
        };

        string result = await Open(fake);

        Assert.StartsWith("[Warn]", result);
        Assert.Contains("did not land (reads back 'TwinCAT RT (x86)', tried twice)", result);
        Assert.Contains("twincat_set_target", result);
        Assert.Contains("Target64Bit=\"true\"", result);
        Assert.Equal(2, fake.CallLog.Count(c => c.StartsWith("SetActivePlatform", StringComparison.Ordinal)));
    }

    // #97: right after a notice the XAE showed while loading, the first attempt can miss; the second one lands.
    [Fact]
    public async Task Open_PlatformChangeLandsOnTheSecondAttempt()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            FakeProjectTarget = Info("TwinCAT RT (x86)", true),
            SetActivePlatformMisses = 1,
        };

        string result = await Open(fake);

        Assert.StartsWith("Opened ", result);
        Assert.Contains("set to 'TwinCAT RT (x64)' (read back)", result);
        Assert.Equal(2, fake.CallLog.Count(c => c.StartsWith("SetActivePlatform", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Open_PlatformChangeThrows_KeepsTheWarning()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            FakeProjectTarget = Info("TwinCAT RT (x86)", true),
            SetActivePlatformThrows = new InvalidOperationException("refused"),
        };

        string result = await Open(fake);

        Assert.StartsWith("[Warn]", result);
        Assert.Contains("did not land (reads back 'unknown', tried twice)", result);
    }

    // #110: Safety notices held the open past the wait; the result named neither the platform nor twincat_set_target.
    [Fact]
    public async Task Open_HeldByADialog_SaysHowToGoOnAndNamesSetTarget()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            OpenThrows = ComCall.Blocked("Microsoft Visual Studio", TimeSpan.FromSeconds(49.7),
                new System.Runtime.InteropServices.COMException("busy", ComCall.RPC_E_SERVERCALL_RETRYLATER)),
        };

        string result = await Open(fake);

        Assert.StartsWith($"[Error] Opening {_sln} is held by an XAE dialog 'Microsoft Visual Studio'", result);
        Assert.Contains("twincat_xae_dialog_answer", result);
        Assert.Contains("twincat_set_target", result);
        Assert.Contains("TwinCAT RT (x64)", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetActivePlatform", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Open_HeldByADialog_X86Project_NamesNoPlatform()
    {
        File.WriteAllText(Path.Combine(_root, "Proj", "Proj.tsproj"),
            "<TcSmProject TcVersion=\"3.1.4024.22\"><Project Target64Bit=\"false\"/></TcSmProject>");
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            OpenThrows = ComCall.Blocked("Microsoft Visual Studio", TimeSpan.FromSeconds(50),
                new System.Runtime.InteropServices.COMException("busy", ComCall.RPC_E_SERVERCALL_RETRYLATER)),
        };

        string result = await Open(fake);

        Assert.StartsWith("[Error] Opening ", result);
        Assert.DoesNotContain("twincat_set_target", result);
    }

    [Theory]
    [InlineData("TwinCAT RT (x64)", true)]
    [InlineData("TwinCAT RT (x86)", false)]
    [InlineData("ARMV7-A", true)]
    public async Task Open_NothingToRestore_LeavesThePlatform(string platform, bool target64Bit)
    {
        var fake = new FakeTwinCatSession { IsConnected = true, FakeProjectTarget = Info(platform, target64Bit) };

        await Open(fake);

        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetActivePlatform", StringComparison.Ordinal));
    }
}
