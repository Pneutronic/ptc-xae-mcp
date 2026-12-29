using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issues #169 and #172 and their siblings: a call that returned is not a success, and a message names the cause
/// rather than what followed from it.
/// </summary>
public class UnverifiedSuccessTests
{
    private const string SvdxRefusal =
        "Could not start a Record from an .svdx File. Extract Configuration first to start a new Record.";

    private static BuildError Error(string text) => new("error", text, null, null);

    // An Error List that gains `added` once the call was made.
    private sealed class Scope(params BuildError[] added)
    {
        public List<BuildError> List { get; } = [Error("left over from before")];
        public int Calls;

        public IReadOnlyList<BuildError> Read() => List.ToList();

        public void Call()
        {
            Calls++;
            List.AddRange(added);
        }
    }

    private static string Start(Scope scope, string? state) =>
        ScopeRecordFlow.Start(scope.Read, scope.Call, () => state, _ => { });

    private static string Stop(Scope scope, string? state) =>
        ScopeRecordFlow.Stop(scope.Read, scope.Call, () => state, _ => { });

    [Theory]
    [InlineData("error", null)]
    [InlineData("warning", null)]
    [InlineData("error", ScopeViewState.Config)]
    public void Start_RefusalInTheErrorList_IsErrorWithTheXaeTextAndExtractConfiguration(string level, string? state)
    {
        var scope = new Scope(new BuildError(level, SvdxRefusal, null, null));

        string result = Start(scope, state);

        Assert.StartsWith("[Error]", result);
        Assert.Contains(SvdxRefusal, result);
        Assert.Contains("right-click the YT Scope Project > Extract Configuration", result);
        Assert.DoesNotContain("left over", result);
        Assert.Equal(1, scope.Calls);
    }

    [Fact]
    public void Start_RefusalThatAppearsLate_IsStillReported()
    {
        var scope = new Scope();
        int sleeps = 0;

        string result = ScopeRecordFlow.Start(scope.Read, scope.Call, () => null,
            _ => { if (++sleeps == 2) scope.List.Add(Error(SvdxRefusal)); });

        Assert.StartsWith("[Error]", result);
        Assert.Contains(SvdxRefusal, result);
    }

    [Fact]
    public void Start_NoEnabledAcquisition_IsARefusal()
    {
        string result = Start(new Scope(Error("'TwinCAT Scope View': No enabled acquisition in current Scope project.")), null);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("was not started", result);
    }

    [Fact]
    public void Stop_SlowErrorList_EndsAfterTheWindow()
    {
        int sleeps = 0;

        ScopeRecordFlow.Stop(() => [], () => { }, () => null, _ =>
        {
            sleeps++;
            Thread.Sleep(ScopeRecordFlow.SettleWindow + TimeSpan.FromMilliseconds(100));
        });

        Assert.Equal(1, sleeps);
    }

    [Fact]
    public void Start_SameRefusalAsBefore_CountsAsNew()
    {
        var scope = new Scope(Error(SvdxRefusal));
        scope.List.Add(Error(SvdxRefusal));

        Assert.StartsWith("[Error]", Start(scope, null));
    }

    [Fact]
    public void Start_StateUnreadable_SaysNotConfirmed()
    {
        string result = Start(new Scope(), null);

        Assert.DoesNotContain("Recording started", result);
        Assert.DoesNotContain("[Error]", result);
        Assert.Contains("not confirmed", result);
    }

    [Fact]
    public void Start_StateReadsRecord_Started()
    {
        string result = Start(new Scope(Error("unrelated ADS log")), ScopeViewState.Record);

        Assert.StartsWith("Recording started", result);
        Assert.Contains("unrelated ADS log", result);
    }

    [Fact]
    public void Start_StateStaysConfig_IsError() =>
        Assert.StartsWith("[Error]", Start(new Scope(), ScopeViewState.Config));

    [Fact]
    public void Start_ErrorListUnreadable_SaysSo()
    {
        string result = ScopeRecordFlow.Start(
            () => throw new InvalidOperationException("no list"), () => { }, () => null, _ => { });

        Assert.Contains("Error List could not be read", result);
        Assert.Contains("not confirmed", result);
    }

    [Fact]
    public void Start_StateReadThrows_SaysNotConfirmedAndCallsOnce()
    {
        var scope = new Scope();
        string result = ScopeRecordFlow.Start(scope.Read, scope.Call,
            () => throw new System.Runtime.InteropServices.COMException("busy", unchecked((int)0x8001010A)), _ => { });

        Assert.Contains("not confirmed", result);
        Assert.Equal(1, scope.Calls);
    }

    [Fact]
    public void Start_BusyXae_CallsOnce()
    {
        int calls = 0;
        string result = ScopeRecordFlow.Start(
            () => [],
            () => { calls++; throw new System.Runtime.InteropServices.COMException("busy", unchecked((int)0x8001010A)); },
            () => null, _ => { });

        Assert.Equal(1, calls);
        Assert.StartsWith("[Error]", result);
        Assert.Contains("not sent again", result);
    }

    [Fact]
    public void Start_CallThrows_NamesTheErrorListReason()
    {
        var scope = new Scope();
        string result = ScopeRecordFlow.Start(scope.Read, () =>
        {
            scope.List.Add(Error(SvdxRefusal));
            throw new InvalidOperationException("E_FAIL");
        }, () => null, _ => { });

        Assert.Contains("E_FAIL", result);
        Assert.Contains(SvdxRefusal, result);
    }

    [Fact]
    public void Stop_StillRecording_IsError() =>
        Assert.StartsWith("[Error]", Stop(new Scope(), ScopeViewState.Record));

    [Fact]
    public void Stop_StateUnreadable_SaysNotConfirmed()
    {
        string result = Stop(new Scope(), null);

        Assert.DoesNotContain("Recording stopped", result);
        Assert.Contains("not confirmed", result);
    }

    [Fact]
    public void Stop_StateReadsReply_Stopped() =>
        Assert.StartsWith("Recording stopped", Stop(new Scope(), ScopeViewState.Reply));

    // ---- recorded .svdx as the scope root -----------------------------------

    [Theory]
    [InlineData(@"C:\m\run.svdx", null, "run.svdx")]
    [InlineData(null, "run.SVDX", "run.SVDX")]
    [InlineData(@"C:\m\Scope.tcscopex", "Scope", null)]
    public void RecordedRoot_ByRootFileOrName(string? file, string? name, string? expected) =>
        Assert.Equal(expected, ScopeRecordedRoot.Find(file, name, null));

    [Theory]
    [InlineData("<Content Include=\"run.svdx\" />", "run.svdx")]
    [InlineData("<Content Include=\"Scope.tcscopex\" /><Content Include=\"run.svdx\" />", null)]
    [InlineData("<Content Include=\"Scope.tcscopex\" />", null)]
    public void RecordedRoot_ByProjectFile(string items, string? expected)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $"<Project><ItemGroup>{items}</ItemGroup></Project>");
            Assert.Equal(expected, ScopeRecordedRoot.Find(null, "YT Scope Project", path));
        }
        finally { File.Delete(path); }
    }

    // ---- export to a fixed path ---------------------------------------------

    [Fact]
    public void FileStamp_FileLeftByAnEarlierExport_IsNotSuccess()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "old");
            FileStamp? before = FileStamp.Of(path);

            var ex = Assert.Throws<InvalidOperationException>(() => FileStamp.RequireWritten(path, before, "Export"));
            Assert.Contains("earlier export", ex.Message);

            File.WriteAllText(path, "new data");
            FileStamp.RequireWritten(path, before, "Export");
        }
        finally { File.Delete(path); }
    }

    // ---- foreground ---------------------------------------------------------

    [Fact]
    public void ForegroundRaise_TriesAgainUntilWindowsAllows()
    {
        int raises = 0;
        Assert.True(ForegroundRaise.Run(() => raises++, () => raises >= 3, _ => { }));
        Assert.Equal(3, raises);
    }

    [Fact]
    public void ForegroundRaise_GivesUpWithinTheBound()
    {
        int raises = 0;
        var slept = TimeSpan.Zero;
        Assert.False(ForegroundRaise.Run(() => raises++, () => false, d => slept += d));
        Assert.Equal(ForegroundRaise.Attempts, raises);
        Assert.Equal(ForegroundRaise.Attempts * ForegroundRaise.Settle, slept);
    }

    [Fact]
    public void ForegroundRaise_WaitsForALateChangeBeforeAskingAgain()
    {
        int raises = 0;
        var slept = TimeSpan.Zero;
        Assert.True(ForegroundRaise.Run(
            () => raises++, () => slept >= TimeSpan.FromSeconds(1.5), d => slept += d));
        Assert.Equal(1, raises);
    }

    [Fact]
    public void TrialLicense_BusyXae_IsWaitedOut()
    {
        int reads = 0;
        int result = TrialLicenseButtonFlow.ReadWhenIdle(
            () => ++reads < 3
                ? throw new System.Runtime.InteropServices.COMException("rejected", unchecked((int)0x80010001))
                : 42,
            TimeSpan.FromSeconds(30));

        Assert.Equal(42, result);
        Assert.Equal(3, reads);
    }

    [Fact]
    public void TrialLicense_ForegroundRefused_StartsWithThatCauseAndTheAction()
    {
        var outcome = TrialLicenseButtonFlow.Run(
            () => false, () => new("selected 'Lizenz'", ForegroundRefused: true), TimeSpan.Zero, _ => { });

        string message = TrialLicenseButtonFlow.Describe(outcome);

        Assert.StartsWith("[Error] Windows refused to bring the XAE to the foreground", message);
        Assert.Contains("Click the XAE window", message);
        Assert.DoesNotContain("button not found", message);
    }

    [Fact]
    public void GotoLine_ForegroundRefusedAndNoDialog_NamesTheForegroundFirst()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.FakeGotoLineResult = new GotoLineResult(
            "TIPC^P", EditorSection.Implementation, 3, Opened: true, AlreadyOpen: false, PaneFocused: false,
            DialogSeen: false, CursorConfirmed: false, ForegroundRequested: true, ForegroundConfirmed: false,
            Trigger: null, Note: null);

        var (summary, _) = new EditorNavigationCoordinator(fake).GotoLine("TIPC^P", 3, null);

        Assert.StartsWith("[Error] Windows refused to bring the XAE to the foreground", summary);
    }

    [Fact]
    public void OpenObject_SysmanForegroundRefused_DoesNotClaimItOpened()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.FakeOpenObjectResult = new OpenObjectResult(
            "TIRC^License", OpenObjectKind.SysmanNode, Opened: true, AlreadyOpen: false,
            ForegroundRequested: true, ForegroundConfirmed: false, Note: null);

        var (summary, _) = new PlcCodeCoordinator(fake).OpenObject("TIRC^License");

        Assert.StartsWith("Windows refused", summary);
        Assert.Contains("click the XAE window", summary);
    }

    [Fact]
    public void LegacyLogout_UnreadableState_IsNotReportedAsOffline()
    {
        string message = TwinCatComSession.LegacyLogoutMessage("Debugger.Stop()", null);

        Assert.DoesNotContain("now offline", message);
        Assert.Contains("not confirmed", message);
    }
}
