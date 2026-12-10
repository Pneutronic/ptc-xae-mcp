using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// The disk side of twincat_safety_run_commands: parsing the statements, the checks against the group file before
/// anything is sent to the editor, and the read-back after the editor saved. The group files here are written the
/// way the graphical TwinSAFE editor writes them (element and attribute names), with neutral names.
/// </summary>
public sealed class SafetyCommandScriptTests : IDisposable
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Safety", "TemplateProject");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-safety-cmd-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _splcproj;
    private readonly string _sal;

    public SafetyCommandScriptTests()
    {
        foreach (string f in Directory.EnumerateFiles(FixtureDir, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(_dir, Path.GetRelativePath(FixtureDir, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        _splcproj = Path.Combine(_dir, "TemplateProject.splcproj");
        _sal = Path.Combine(_dir, "TwinSafeGroup1", "TwinSafeGroup1.sal");
        File.WriteAllText(_sal, Sal());
        File.SetLastWriteTimeUtc(_sal, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    // ---- a group file as the editor writes it ---------------------------------------------------------

    private const string Ns = "http://schemas.microsoft.com/dsltools/SafetyApplicationLanguage";

    // One built-in block: element fB<Type>, the editor's own name, the instance name and its ports.
    private static string Estop(string name, string instance) => $"""
        <networkHasFunctionBlocks Id="a"><fBEstop Id="b" name="{name}" instanceName="{instance}" functionName="safeEstop">
          <inPorts>
            <functioBlockHasInPorts Id="c"><inPort Id="d" name="EStopIn1" portName="EStopIn1" /></functioBlockHasInPorts>
            <functioBlockHasInPorts Id="e"><inPort Id="f" name="EStopIn2" portName="EStopIn2" /></functioBlockHasInPorts>
          </inPorts>
          <outPorts><functioBlockHasOutPorts Id="g"><outPort Id="h" name="EStopOut" portName="EStopOut" /></functioBlockHasOutPorts></outPorts>
          <parameterPorts><functioBlockHasParameterPorts Id="i"><parameterPort Id="j" name="Restart" portName="RestartParam" /></functioBlockHasParameterPorts></parameterPorts>
        </fBEstop></networkHasFunctionBlocks>
        """;

    private const string UserBlock = """
        <networkHasFunctionBlocks Id="k"><userFunctionBlock Id="l" name="UserFunctionBlock1" instanceName="AxisGuard">
          <inPorts><userFunctionBlockHasInPorts Id="m"><metaInPort Id="n" name="Enable" portName="Enable" /></userFunctionBlockHasInPorts></inPorts>
          <outPorts><userFunctionBlockHasOutPorts Id="o"><metaOutPort Id="p" name="Released" portName="Released" /></userFunctionBlockHasOutPorts></outPorts>
        </userFunctionBlock></networkHasFunctionBlocks>
        """;

    private static string Variable(string name, string monikerElement, string moniker) => $"""
        <safetyApplicationHasVariables Id="q"><variable Id="r" name="{name}" isLocal="false"><targetUsages><variableHasTargetUsages Id="s"><variableUsages Id="t"><usages>
          <variableUsagesHasUsages Id="u"><fbPortUsage Id="v"><functionBlockPort><fbPortUsageReferencesFunctionBlockPort Id="w"><{monikerElement} name="{moniker}" /></fbPortUsageReferencesFunctionBlockPort></functionBlockPort></fbPortUsage></variableUsagesHasUsages>
        </usages></variableUsages></variableHasTargetUsages></targetUsages></variable></safetyApplicationHasVariables>
        """;

    /// <summary>Two networks ("Inputs", "Outputs"); Inputs holds a safeEstop "FBStop" (EStopIn1 = SI_Stop_K1) and a user FB "AxisGuard".</summary>
    private static string Sal(string extraBlocksInOutputs = "", string extraVariables = "") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <safetyApplication Crc="1" dslVersion="1.5.0.0" Id="x" xmlns="{Ns}">
          <networks>
            <safetyApplicationHasNetworks Id="y"><Network Id="z" name="Network1" networkName="Inputs"><functionBlocks>
              {Estop("FBEstop1", "FBStop")}
              {UserBlock}
            </functionBlocks></Network></safetyApplicationHasNetworks>
            <safetyApplicationHasNetworks Id="y2"><Network Id="z2" name="Network2" networkName="Outputs"><functionBlocks>
              {extraBlocksInOutputs}
            </functionBlocks></Network></safetyApplicationHasNetworks>
          </networks>
          <variables>
            {Variable("SI_Stop_K1", "inPortMoniker", "//Network1/FBEstop1/EStopIn1")}
            {extraVariables}
          </variables>
        </safetyApplication>
        """;

    private static IReadOnlyList<SafetyCommand> Commands(string script)
    {
        SafetyCommandParseResult parsed = SafetyCommandScript.Parse(script);
        Assert.Empty(parsed.Errors);
        return parsed.Commands;
    }

    // ---- parsing --------------------------------------------------------------------------------------

    [Fact]
    public void Parse_BothStatementKinds_NumberedFromOne()
    {
        var commands = Commands("safeEstop FBDoor Inputs;\r\nFBDoor->EStopIn1 = SI_Door_K1 ;\n  FBDoor->EStopOut=Door_Ok;");

        Assert.Equal(3, commands.Count);
        Assert.Equal(new SafetyCommand(1, "safeEstop FBDoor Inputs", SafetyCommandKind.AddFunctionBlock, "safeEstop", "FBDoor", "Inputs", "", ""), commands[0]);
        Assert.Equal(new SafetyCommand(2, "FBDoor->EStopIn1 = SI_Door_K1", SafetyCommandKind.AssignVariable, "", "FBDoor", "", "EStopIn1", "SI_Door_K1"), commands[1]);
        Assert.Equal("Door_Ok", commands[2].Variable);
        Assert.Equal("safeEstop FBDoor Inputs; FBDoor->EStopIn1 = SI_Door_K1; FBDoor->EStopOut=Door_Ok;", SafetyCommandScript.Join(commands));
    }

    [Theory]
    [InlineData(null, "empty")]
    [InlineData("  ;; ", "no statement")]
    [InlineData("FBA->AndOut = FBB->AndIn1;", "connecting two function blocks")]
    [InlineData("safeEstop FBDoor;", "only selects")]
    [InlineData("FBDoor -> EStopIn1 = X;", "not a statement")]
    [InlineData("FBDoor->EStopIn1 = 1Var;", "not a statement")]
    [InlineData("safeEstop FBDoor Inputs\nFBDoor->EStopIn1 = X;", "one line")]
    public void Parse_Invalid_NamesTheProblem(string? script, string expected)
    {
        SafetyCommandParseResult parsed = SafetyCommandScript.Parse(script);
        Assert.Empty(parsed.Commands);
        Assert.Contains(expected, Assert.Single(parsed.Errors));
    }

    [Fact]
    public void Parse_KeepsValidStatements_NextToAnInvalidOne_ButReportsIt()
    {
        SafetyCommandParseResult parsed = SafetyCommandScript.Parse("safeAnd FBA Inputs; this is no statement; FBA->AndIn1 = X;");
        Assert.Equal(2, parsed.Commands.Count);
        Assert.StartsWith("#2 'this is no statement'", Assert.Single(parsed.Errors));
    }

    // ---- the model of a group file ----------------------------------------------------------------------

    [Fact]
    public void Model_ReadsNetworksBlocksPortsAndVariables()
    {
        SafetySalModel model = SafetySalModel.Parse(Sal());

        Assert.Equal(new[] { "Inputs", "Outputs" }, model.Networks.Select(n => n.NetworkName));
        SalGroupBlock stop = Assert.Single(model.FunctionBlocks, f => f.InstanceName == "FBStop");
        Assert.Equal("safeEstop", stop.FunctionName);
        Assert.Equal(new[] { "EStopIn1", "EStopIn2", "EStopOut" }, stop.Ports);   // the parameter port takes no variable
        Assert.Equal("//Network1/FBEstop1/EStopIn1", stop.Moniker("EStopIn1"));

        SalGroupBlock user = Assert.Single(model.FunctionBlocks, f => f.InstanceName == "AxisGuard");
        Assert.Null(user.FunctionName);
        Assert.Equal(new[] { "Enable", "Released" }, user.Ports);
        Assert.Equal(new[] { "SI_Stop_K1" }, model.PortVariables["//Network1/FBEstop1/EStopIn1"]);
    }

    [Fact]
    public void Model_NotAGroupFile_Throws()
    {
        Assert.Contains("not readable XML", Assert.Throws<InvalidOperationException>(() => SafetySalModel.Parse("nope")).Message);
        Assert.Contains("<safetyApplication>", Assert.Throws<InvalidOperationException>(() => SafetySalModel.Parse("<Project />")).Message);
    }

    // ---- preflight --------------------------------------------------------------------------------------

    [Fact]
    public void Preflight_ScriptThatFits_HasNoProblem()
    {
        var problems = SafetyCommandScript.Preflight(
            Commands("safeMon FBDoor Outputs; FBDoor->MonIn1 = SI_Door_K1; FBStop->EStopIn2 = SI_Stop_K2; AxisGuard->Enable = Stop_Ok;"),
            SafetySalModel.Parse(Sal()));
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("safeStop FBDoor Outputs;", "is not a function block type of the command line")]
    [InlineData("safeestop FBDoor Outputs;", "did you mean 'safeEstop'")]
    [InlineData("safeMon FBDoor Network2;", "no network 'Network2' (networks: Inputs, Outputs)")]
    [InlineData("safeMon FBStop Outputs;", "'FBStop' already exists")]
    [InlineData("safeMon FBDoor Outputs; safeMon FBDoor Outputs;", "'FBDoor' already exists")]
    [InlineData("FBDoor->MonIn1 = X; safeMon FBDoor Outputs;", "does not create it before this statement")]
    [InlineData("FBStop->EStopIn9 = X;", "no port 'EStopIn9' (ports: EStopIn1, EStopIn2, EStopOut)")]
    [InlineData("FBStop->RestartParam = X;", "no port 'RestartParam'")]
    [InlineData("FBStop->EStopIn1 = Other;", "already carries 'SI_Stop_K1'")]
    [InlineData("FBStop->EStopIn1 = SI_Stop_K1;", "'SI_Stop_K1' is already assigned")]
    [InlineData("FBStop->EStopIn2 = A; FBStop->EStopIn2 = B;", "the script already assigns 'A'")]
    [InlineData("AxisGuard->Nope = X;", "no port 'Nope' (ports: Enable, Released)")]
    public void Preflight_NamesWhatDoesNotFit(string script, string expected)
    {
        var problems = SafetyCommandScript.Preflight(Commands(script), SafetySalModel.Parse(Sal()));
        Assert.Contains(expected, Assert.Single(problems));
    }

    [Fact]
    public void Preflight_TwoNetworksWithOneName_IsAmbiguous()
    {
        string sal = Sal().Replace("networkName=\"Outputs\"", "networkName=\"Inputs\"", StringComparison.Ordinal);
        var problems = SafetyCommandScript.Preflight(Commands("safeMon FBDoor Inputs;"), SafetySalModel.Parse(sal));
        Assert.Contains("2 networks are named 'Inputs'", Assert.Single(problems));
    }

    // ---- read-back --------------------------------------------------------------------------------------

    private static string Saved() => Sal(
        extraBlocksInOutputs: Estop("FBEstop1", "FBDoor"),   // the editor's own name repeats per network
        extraVariables: Variable("SI_Door_K1", "inPortMoniker", "//Network2/FBEstop1/EStopIn1")
                      + Variable("Stop_Ok", "metaInPortMoniker", "//Network1/UserFunctionBlock1/Enable"));

    [Fact]
    public void Verify_EveryStatementInTheSavedFile_NoMismatch()
    {
        var commands = Commands("safeEstop FBDoor Outputs; FBDoor->EStopIn1 = SI_Door_K1; AxisGuard->Enable = Stop_Ok;");
        Assert.Empty(SafetyCommandScript.Verify(commands, SafetySalModel.Parse(Saved())));
    }

    [Theory]
    [InlineData("safeEstop FBGate Outputs;", "no function block 'FBGate'")]
    [InlineData("safeMon FBDoor Outputs;", "'FBDoor' is a 'safeEstop'")]
    [InlineData("safeEstop FBDoor Inputs;", "is in network 'Outputs'")]
    [InlineData("FBDoor->EStopIn2 = SI_Door_K2;", "no variable on FBDoor->EStopIn2")]
    [InlineData("FBDoor->EStopIn1 = SI_Other;", "has 'SI_Door_K1' on FBDoor->EStopIn1")]
    public void Verify_NamesWhatTheSavedFileDoesNotShow(string script, string expected)
    {
        var mismatches = SafetyCommandScript.Verify(Commands(script), SafetySalModel.Parse(Saved()));
        Assert.Contains(expected, Assert.Single(mismatches));
    }

    // ---- planner: project + group file on disk ------------------------------------------------------------

    [Fact]
    public void Plan_SingleGroup_IsPickedWithoutAName()
    {
        SafetyCommandPlan plan = SafetyCommandPlanner.Plan(_splcproj, null, "safeMon FBDoor Outputs; FBDoor->MonIn1 = SI_Door_K1;");

        Assert.Equal("TwinSafeGroup1", plan.Group);
        Assert.Equal(_sal, plan.SalFullPath);
        Assert.Equal(2, plan.Commands.Count);
    }

    [Fact]
    public void Plan_UnknownGroup_ListsTheGroups()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyCommandPlanner.Plan(_splcproj, "Other", "safeMon FBDoor Outputs;"));
        Assert.Contains("no group 'Other' (groups: TwinSafeGroup1)", ex.Message);
    }

    [Fact]
    public void Plan_ScriptThatDoesNotFit_ListsEveryProblem_AndSaysNothingWasSent()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            SafetyCommandPlanner.Plan(_splcproj, "twinsafegroup1", "safeMon FBDoor Nowhere; FBStop->EStopIn9 = X;"));
        Assert.Contains("nothing was sent to the editor", ex.Message);
        Assert.Contains("#1 'safeMon FBDoor Nowhere'", ex.Message);
        Assert.Contains("#2 'FBStop->EStopIn9 = X'", ex.Message);
    }

    [Fact]
    public void ReadBack_FileNotWritten_IsAnError()
    {
        SafetyCommandPlan plan = SafetyCommandPlanner.Plan(_splcproj, null, "safeEstop FBDoor Outputs;");
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyCommandPlanner.ReadBack(plan));
        Assert.Contains("was not written", ex.Message);
    }

    [Fact]
    public void ReadBack_SavedFileShowsTheScript_Passes_AndAMissingStatementFails()
    {
        SafetyCommandPlan plan = SafetyCommandPlanner.Plan(_splcproj, null, "safeEstop FBDoor Outputs; FBDoor->EStopIn1 = SI_Door_K1;");
        File.WriteAllText(_sal, Saved());                       // the editor's part
        SafetyCommandPlanner.ReadBack(plan);
        Assert.Contains("2 statements accepted", SafetyCommandPlanner.Describe(plan, saved: true));
        Assert.Contains("1 function blocks created, 1 variables assigned", SafetyCommandPlanner.Describe(plan, saved: true));

        SafetyCommandPlan more = plan with { Commands = Commands("safeEstop FBDoor Outputs; FBDoor->EStopIn2 = SI_Door_K2;"), SalWriteTimeUtc = DateTime.MinValue };
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyCommandPlanner.ReadBack(more));
        Assert.Contains("does not show 1 of 2 statements", ex.Message);
        Assert.Contains("#2 'FBDoor->EStopIn2 = SI_Door_K2'", ex.Message);
    }
}
