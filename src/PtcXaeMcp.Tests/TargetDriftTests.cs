using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issue #155: after the XAE put the target back on the local system, twincat_activate_config activated there. The
/// activation now refuses when the target differs from the one twincat_set_target set in this session, names the
/// target it went to, and warns when the target changed while it ran.
/// </summary>
public class TargetDriftTests
{
    private const string Sln = @"C:\proj\Machine.sln";
    private const string Remote = "5.80.201.232.1.1";
    private const string Local = "199.4.42.250.1.1";

    private static ProjectTargetInfo Target(string? netId) => new("TwinCAT OS (x64)", netId, [], []);

    [Fact]
    public void Check_SameTarget_IsNull() =>
        Assert.Null(TargetDrift.Check(new SessionTarget(Sln, Remote), Sln, " " + Remote + " "));

    [Fact]
    public void Check_OtherTarget_NamesBoth()
    {
        string? drift = TargetDrift.Check(new SessionTarget(Sln, Remote), Sln, Local);

        Assert.NotNull(drift);
        Assert.Contains($"target is now {Local}", drift);
        Assert.Contains($"twincat_set_target set {Remote}", drift);
    }

    [Theory]
    [InlineData(null, Sln, Local)]                      // nothing set in this session
    [InlineData(Remote, @"C:\other\Other.sln", Local)]  // set for another solution
    [InlineData(Remote, Sln, null)]                     // the XAE did not say
    [InlineData(Remote, Sln, "")]                       // not a literal NetId: not judged
    [InlineData("MyTarget", Sln, Local)]                // symbolic target set: not judged
    public void Check_NotJudged_IsNull(string? setNetId, string solution, string? current) =>
        Assert.Null(TargetDrift.Check(setNetId is null ? null : new SessionTarget(Sln, setNetId), solution, current));

    [Fact]
    public void Check_SolutionPathCompareIgnoresCase() =>
        Assert.NotNull(TargetDrift.Check(new SessionTarget(Sln.ToUpperInvariant(), Remote), Sln, Local));

    private static FakeTwinCatSession Session(string? current) => new()
    {
        IsConnected = true,
        SolutionOpen = true,
        ActiveSlnPath = Sln,
        FakeProjectTarget = Target(current),
        FakeActivateResult = new ActivateResult(true, "Configuration activated."),
    };

    [Fact]
    public void Activate_TargetResetSinceSetTarget_RefusesBeforeActivating()
    {
        var fake = Session(Local);
        fake.LastSetTarget = new SessionTarget(Sln, Remote);

        string result = new BuildCoordinator(fake).ActivateConfig(autoConfirmRestart: true);

        Assert.StartsWith($"[Error] The project's target is now {Local}, but twincat_set_target set {Remote}", result);
        Assert.Contains("Nothing was activated", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("ActivateConfig(", StringComparison.Ordinal));
    }

    [Fact]
    public void Activate_TargetAsSet_ActivatesAndNamesTarget()
    {
        var fake = Session(Remote);
        fake.SetTarget(Remote, null);

        string result = new BuildCoordinator(fake).ActivateConfig();

        Assert.StartsWith("Activated: Configuration activated.", result);
        Assert.Contains($"target: {Remote}", result);
        Assert.DoesNotContain("[Warn]", result);
    }

    [Fact]
    public void Activate_NoSetTargetInSession_ActivatesAsBefore()
    {
        var fake = Session(Local);

        string result = new BuildCoordinator(fake).ActivateConfig();

        Assert.StartsWith("Activated:", result);
    }

    [Fact]
    public void Activate_TargetChangesDuringActivation_Warns()
    {
        var fake = Session(Remote);
        fake.OnActivateConfig = () => fake.FakeProjectTarget = Target(Local);

        string result = new BuildCoordinator(fake).ActivateConfig();

        Assert.StartsWith("Activated:", result);
        Assert.Contains($"[Warn] The project's target changed during the activation: it was {Remote}, it is now {Local}.", result);
    }

    [Fact]
    public void Activate_Failure_NamesTheTarget()
    {
        var fake = Session(Local);
        fake.FakeActivateResult = new ActivateResult(false, "TcIo server did not start.");

        string result = new BuildCoordinator(fake).ActivateConfig();

        Assert.StartsWith("[Error] Activation failed: TcIo server did not start.", result);
        Assert.Contains($"Target: {Local}.", result);
    }
}
