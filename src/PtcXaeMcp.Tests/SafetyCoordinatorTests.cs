using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>Issue #153 (D-8): the safety write goes through a validating coordinator.</summary>
public class SafetyCoordinatorTests
{
    private static FakeTwinCatSession Open() => new() { IsConnected = true, SolutionOpen = true };

    [Theory]
    [InlineData(@"..\..\bSI_Evil", 2)]
    [InlineData("xNoPrefix", 2)]
    [InlineData("bSI_Ok", 3)]
    [InlineData("", 2)]
    public void AddAliasDevice_Invalid_ReturnsError_WithoutTouchingTheSession(string name, int subType)
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).AddAliasDevice(name, subType, null);
        Assert.StartsWith("[Error]", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void AddAliasDevice_Valid_DelegatesWithGroup()
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).AddAliasDevice("bSQ_Request", 1, " Group2 ");
        Assert.Contains("SafetyAddAliasDevice(signal=bSQ_Request,subType=1,group=Group2)", fake.CallLog);
        Assert.False(result.StartsWith("[Error]", StringComparison.Ordinal), result);
    }

    [Fact]
    public void AddAliasDevice_SessionThrows_IsError()
    {
        var fake = Open();
        fake.SafetyAddAliasDeviceThrows = new InvalidOperationException("Rolled back — the .sds was removed");
        string result = new SafetyCoordinator(fake).AddAliasDevice("bSI_Ok", 2, null);
        Assert.Equal("[Error] Rolled back — the .sds was removed", result);
    }

    [Fact]
    public void AddAliasDevice_NoSafetyProject_IsError()
    {
        var fake = Open();
        fake.SafetyAddAliasDeviceResult = "No TwinCAT Safety project (.splcproj) found in the open solution.";
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AddAliasDevice("bSI_Ok", 2, null));
    }

    [Fact]
    public void AddAliasDevice_NoSolution_IsError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AddAliasDevice("bSI_Ok", 2, null));
        Assert.Empty(fake.CallLog);
    }

    // ── rename ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("", "bSQ_Request")]
    [InlineData("   ", "bSQ_Request")]
    [InlineData("Standard In Var 1", "")]
    [InlineData("Standard In Var 1", "bSQ Request")]       // not an IEC identifier
    [InlineData("Standard In Var 1", @"..\bSQ_Evil")]      // path element
    [InlineData("Standard In Var 1", "xRequest")]          // no safety prefix
    [InlineData("bSQ_Request", "bSQ_Request")]             // same name
    public void RenameAliasDevice_Invalid_ReturnsError_WithoutTouchingTheSession(string oldName, string newName)
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).RenameAliasDevice(oldName, newName);
        Assert.StartsWith("[Error]", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void RenameAliasDevice_DefaultNameWithSpaces_IsAcceptedAsOldName()
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).RenameAliasDevice("Standard In Var 1", "bSQ_Request");
        Assert.Contains("SafetyRenameAliasDevice(old=Standard In Var 1,new=bSQ_Request)", fake.CallLog);
        Assert.Equal("(fake rename)", result);
    }

    [Fact]
    public void RenameAliasDevice_SessionThrows_IsError()
    {
        var fake = Open();
        fake.SafetyRenameAliasDeviceThrows = new InvalidOperationException("Alias device 'x' not found in the safety project");
        Assert.Equal("[Error] Alias device 'x' not found in the safety project",
            new SafetyCoordinator(fake).RenameAliasDevice("x", "bSQ_Request"));
    }

    [Fact]
    public void RenameAliasDevice_NoSolution_IsError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).RenameAliasDevice("Run", "bSQ_Run"));
        Assert.Empty(fake.CallLog);
    }

    [Theory]
    [InlineData("")]                                   // nothing
    [InlineData("FBA->AndOut = FBB->AndIn1;")]         // block-to-block connection: drawn in the editor
    [InlineData("safeAnd FBA Net1; nonsense here;")]   // one bad statement stops the whole script
    public void RunCommands_InvalidScript_ReturnsError_WithoutTouchingTheSession(string commands)
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).RunCommands(null, commands, save: true);
        Assert.StartsWith("[Error]", result);
        Assert.Contains("nothing was sent to the editor", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void RunCommands_ValidScript_ReachesTheSession_WithTrimmedGroup()
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).RunCommands(" Group1 ", "safeAnd FBA Net1; FBA->AndIn1 = X;", save: false);
        Assert.Contains("SafetyRunCommands(group=Group1,save=False,commands=safeAnd FBA Net1; FBA->AndIn1 = X;)", fake.CallLog);
        Assert.Equal("(fake run commands)", result);
    }

    [Fact]
    public void RunCommands_BlankGroup_IsError()
    {
        var fake = Open();
        Assert.StartsWith("[Error] group must not be blank", new SafetyCoordinator(fake).RunCommands("  ", "safeAnd FBA Net1;", save: true));
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void RunCommands_SessionThrows_IsError_AndNoSolutionToo()
    {
        var fake = Open();
        fake.SafetyRunCommandsThrows = new InvalidOperationException("The TwinSAFE editor refused statement #2");
        Assert.Equal("[Error] The TwinSAFE editor refused statement #2",
            new SafetyCoordinator(fake).RunCommands(null, "safeAnd FBA Net1; FBA->AndIn9 = X;", save: true));

        var closed = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new SafetyCoordinator(closed).RunCommands(null, "safeAnd FBA Net1;", save: true));
        Assert.Empty(closed.CallLog);
    }

    [Theory]
    [InlineData("")]                           // nothing
    [InlineData("SI_A Term 5")]                // no direction
    [InlineData("SI_A <- Term 5\nnonsense")]   // one bad line stops the whole call
    public void LinkVariables_InvalidLinks_ReturnError_WithoutTouchingTheSession(string links)
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).LinkVariables(null, links, save: true);
        Assert.StartsWith("[Error]", result);
        Assert.Contains("nothing was changed", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void LinkVariables_ValidLinks_ReachTheSession_WithTrimmedGroup()
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).LinkVariables(" Group1 ", "SI_A <- Term 5 | In1", save: false);
        Assert.Contains("SafetyLinkVariables(group=Group1,save=False,links=SI_A <- Term 5 | In1)", fake.CallLog);
        Assert.Equal("(fake link variables)", result);
    }

    [Fact]
    public void LinkVariables_BlankGroup_SessionThrows_NoSolution_AreErrors()
    {
        var fake = Open();
        Assert.StartsWith("[Error] group must not be blank", new SafetyCoordinator(fake).LinkVariables("  ", "SI_A <- Term 5", save: true));
        Assert.Empty(fake.CallLog);

        fake.SafetyLinkVariablesThrows = new InvalidOperationException("Link #1 failed");
        Assert.Equal("[Error] Link #1 failed", new SafetyCoordinator(fake).LinkVariables(null, "SI_A <- Term 5", save: true));

        var closed = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new SafetyCoordinator(closed).LinkVariables(null, "SI_A <- Term 5", save: true));
        Assert.Empty(closed.CallLog);
    }

    [Fact]
    public void ReadIoMap_SessionThrows_IsError()
    {
        var fake = Open();
        fake.SafetyReadIoMapThrows = new IOException("sharing violation");
        Assert.Equal("[Error] sharing violation", new SafetyCoordinator(fake).ReadIoMap());
    }
}
