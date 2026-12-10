using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// The disk side of twincat_safety_link_variables: parsing the links, the checks against the group file and the
/// alias devices before the editor is asked, and the read-back after the editor saved. The link itself is the
/// editor's (its mapping dialog); these tests play its part by writing the usage into the group file.
/// </summary>
public sealed class SafetyVariableLinkPlannerTests : IDisposable
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Safety", "TemplateProject");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-safety-link-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _splcproj;
    private readonly string _sal;

    public SafetyVariableLinkPlannerTests()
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

    private const string Ns = "http://schemas.microsoft.com/dsltools/SafetyApplicationLanguage";

    private static string Usages(string side, string inner) => inner.Length == 0 ? string.Empty : $"""
        <{side}><variableHas{char.ToUpperInvariant(side[0])}{side[1..]} Id="a"><variableUsages Id="b"><usages>{inner}</usages></variableUsages></variableHas{char.ToUpperInvariant(side[0])}{side[1..]}></{side}>
        """;

    private static string PortUsage(string moniker) =>
        $"""<variableUsagesHasUsages Id="c"><fbPortUsage Id="d"><functionBlockPort><fbPortUsageReferencesFunctionBlockPort Id="e"><inPortMoniker name="{moniker}" /></fbPortUsageReferencesFunctionBlockPort></functionBlockPort></fbPortUsage></variableUsagesHasUsages>""";

    private static string AliasUsage(int sdsId, int channel) =>
        $"""<variableUsagesHasUsages Id="f"><aliasDeviceIoUsage Id="g" sdsId="{sdsId}" channelId="{channel}" functionId="7" /></variableUsagesHasUsages>""";

    private static string Variable(string name, string source = "", string target = "") =>
        $"""<safetyApplicationHasVariables Id="h"><variable Id="i" name="{name}" isLocal="false">{Usages("sourceUsages", source)}{Usages("targetUsages", target)}</variable></safetyApplicationHasVariables>""";

    /// <summary>
    /// SI_Stop_K1: read by a block, no source yet. Stop_Ok: no target yet. SI_Linked: already fed by SDSID 1.
    /// Ok_Used: already has a target. The fixture's alias devices are ErrorAcknowledgement (SDSID 1) and Run (SDSID 2).
    /// </summary>
    private static string Sal(string stopSource = "", string okTarget = "") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <safetyApplication Crc="1" dslVersion="1.5.0.0" Id="x" xmlns="{Ns}">
          <variables>
            {Variable("SI_Stop_K1", source: stopSource, target: PortUsage("//Network1/FBEstop1/EStopIn1"))}
            {Variable("Stop_Ok", target: okTarget)}
            {Variable("SI_Linked", source: AliasUsage(1, 1))}
            {Variable("Ok_Used", target: PortUsage("//Network1/FBAnd1/AndIn1"))}
          </variables>
        </safetyApplication>
        """;

    // ---- parsing --------------------------------------------------------------------------------------

    [Fact]
    public void Parse_InputAndOutput_WithAndWithoutIo()
    {
        var parsed = SafetyVariableLinkPlanner.Parse("SI_Stop_K1 <- Term 5 (EL1918) - Module 1 | FSIN Module 1.Input\r\nStop_Ok->Standard Out Var 1 ; ");

        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Links.Count);
        Assert.Equal(new SafetyVariableLink(1, "SI_Stop_K1 <- Term 5 (EL1918) - Module 1 | FSIN Module 1.Input", "SI_Stop_K1", true, "Term 5 (EL1918) - Module 1", "FSIN Module 1.Input"), parsed.Links[0]);
        Assert.Equal(new SafetyVariableLink(2, "Stop_Ok->Standard Out Var 1", "Stop_Ok", false, "Standard Out Var 1", null), parsed.Links[1]);
        Assert.Equal("source", parsed.Links[0].Side);
        Assert.Equal("target", parsed.Links[1].Side);
    }

    [Theory]
    [InlineData(null, "empty")]
    [InlineData(" ; \n", "no link")]
    [InlineData("SI_Stop_K1 = Run", "expected '<variable> <- <alias device> | <io>'")]
    [InlineData("<- Run", "expected '<variable> <- <alias device> | <io>'")]
    [InlineData("SI Stop <- Run", "'SI Stop' is not a variable name")]
    [InlineData("SI_Stop_K1 <- ", "alias device name is missing")]
    [InlineData("SI_Stop_K1 <- Run | ", "IO name after '|' is missing")]
    public void Parse_Invalid_NamesTheProblem(string? links, string expected)
    {
        var parsed = SafetyVariableLinkPlanner.Parse(links);
        Assert.Empty(parsed.Links);
        Assert.Contains(expected, Assert.Single(parsed.Errors));
    }

    // ---- plan -------------------------------------------------------------------------------------------

    [Fact]
    public void Plan_LinksThatFit_ResolveTheDevicesSdsId()
    {
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(_splcproj, null, "SI_Stop_K1 <- run | In\nStop_Ok -> ErrorAcknowledgement");

        Assert.Equal("TwinSafeGroup1", plan.Group);
        Assert.Equal(2, plan.Links.Count);
        Assert.Equal(("Run", 2), (plan.Links[0].Device, plan.Links[0].SdsId));   // the name as the project spells it
        Assert.Equal(("ErrorAcknowledgement", 1), (plan.Links[1].Device, plan.Links[1].SdsId));
    }

    [Theory]
    [InlineData("SI_Nope <- Run", "no variable 'SI_Nope'")]
    [InlineData("SI_Stop_K1 <- Nowhere", "no alias device 'Nowhere'")]
    [InlineData("SI_Linked <- Run", "'SI_Linked' already has a source")]
    [InlineData("Ok_Used -> Run", "'Ok_Used' already has 1 target(s), which the editor's dialog would replace")]
    [InlineData("SI_Stop_K1 <- Run\nSI_Stop_K1 <- ErrorAcknowledgement", "already set the source of 'SI_Stop_K1'")]
    public void Plan_NamesWhatDoesNotFit_AndSaysNothingWasChanged(string links, string expected)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyVariableLinkPlanner.Plan(_splcproj, null, links));
        Assert.Contains("nothing was changed", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Plan_AVariableMayGetASourceAndATarget_InOneCall()
    {
        // Stop_Ok has neither yet: an input link and an output link on the same variable are two different sides.
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(_splcproj, null, "Stop_Ok <- Run\nStop_Ok -> ErrorAcknowledgement");
        Assert.Equal(new[] { "source", "target" }, plan.Links.Select(l => l.Side));
    }

    [Fact]
    public void UsageCounts_CountEveryKindOfUsagePerSide()
    {
        var counts = SafetyVariableLinkPlanner.VariableUsageCounts(Sal());
        Assert.Equal((0, 1), counts["SI_Stop_K1"]);
        Assert.Equal((0, 0), counts["Stop_Ok"]);
        Assert.Equal((1, 0), counts["SI_Linked"]);
    }

    // ---- read-back --------------------------------------------------------------------------------------

    [Fact]
    public void ReadBack_FileNotWritten_IsAnError()
    {
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(_splcproj, null, "SI_Stop_K1 <- Run");
        Assert.Contains("was not written", Assert.Throws<InvalidOperationException>(() => SafetyVariableLinkPlanner.ReadBack(plan)).Message);
    }

    [Fact]
    public void ReadBack_UsageWithTheDevicesSdsIdOnTheRightSide_Passes()
    {
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(_splcproj, null, "SI_Stop_K1 <- Run | In\nStop_Ok -> ErrorAcknowledgement");
        File.WriteAllText(_sal, Sal(stopSource: AliasUsage(2, 4), okTarget: AliasUsage(1, 1)));   // the editor's part

        var lines = SafetyVariableLinkPlanner.ReadBack(plan);

        Assert.Equal(new[]
        {
            "SI_Stop_K1 <- Run | In  (SDSID 2, channel 4)",
            "Stop_Ok -> ErrorAcknowledgement  (SDSID 1, channel 1)",
        }, lines);
        Assert.Contains("2 variable(s) linked", SafetyVariableLinkPlanner.Describe(plan, lines, []));
    }

    [Theory]
    [InlineData(1, "source")]   // another device's SDSID
    [InlineData(2, "target")]   // the right device on the wrong side
    public void ReadBack_WrongDeviceOrSide_IsAnError(int sdsId, string side)
    {
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(_splcproj, null, "Stop_Ok <- Run");
        File.WriteAllText(_sal, side == "source" ? Sal().Replace(Variable("Stop_Ok"), Variable("Stop_Ok", source: AliasUsage(sdsId, 1)), StringComparison.Ordinal)
                                                 : Sal(okTarget: AliasUsage(sdsId, 1)));

        var ex = Assert.Throws<InvalidOperationException>(() => SafetyVariableLinkPlanner.ReadBack(plan));
        Assert.Contains("does not show 1 of 1", ex.Message);
        Assert.Contains("no source usage of SDSID 2 on 'Stop_Ok'", ex.Message);
    }
}
