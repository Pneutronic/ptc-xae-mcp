using System.Text;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

// twincat_plc_exclude_from_build and what else looks at the flag.
public sealed class PlcExcludeFromBuildTests : IDisposable
{
    private const string Root = "TIPC^Plc^Plc Project";
    private const string Fb = Root + "^POUs^FB_X";
    private const string Main = Root + "^POUs^MAIN";

    private const string Project =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<Project>\r\n" +
        "  <ItemGroup>\r\n" +
        "    <Compile Include=\"POUs\\FB_X.TcPOU\">\r\n" +
        "      <SubType>Code</SubType>\r\n" +
        "    </Compile>\r\n" +
        "    <Compile Include=\"POUs\\MAIN.TcPOU\">\r\n" +
        "      <SubType>Code</SubType>\r\n" +
        "      <ExcludeFromBuild>true</ExcludeFromBuild>\r\n" +
        "    </Compile>\r\n" +
        "    <Compile Include=\"GVLs\\GVL_A.TcGVL\" />\r\n" +
        "  </ItemGroup>\r\n" +
        "</Project>\r\n";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-exclude-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Plcproj => Path.Combine(_dir, "Elsewhere", "Plc.plcproj");

    // The PLC project lies outside the solution folder, as after add_existing IN_PLACE.
    private FakeTwinCatSession Session(string project = Project, bool bom = true)
    {
        string solution = Path.Combine(_dir, "Sln");
        Directory.CreateDirectory(Path.Combine(solution, "Machine"));
        Directory.CreateDirectory(Path.GetDirectoryName(Plcproj)!);
        File.WriteAllText(Plcproj, project, new UTF8Encoding(bom));
        string sln = Path.Combine(solution, "S.sln");
        File.WriteAllText(sln, "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"Machine\", \"Machine\\Machine.tsproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\nEndProject\r\n");
        File.WriteAllText(Path.Combine(solution, "Machine", "Machine.tsproj"),
            "<TcSmProject><Project><Plc><Project Name=\"Plc\" PrjFilePath=\"..\\..\\Elsewhere\\Plc.plcproj\"/></Plc></Project></TcSmProject>");
        return new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ActiveSlnPath = sln };
    }

    private static string Run(FakeTwinCatSession fake, bool? exclude, string path = Fb, string kind = "POU") =>
        new PlcObjectCoordinator(fake).ExcludeFromBuild(path, kind, exclude);

    private static bool Wrote(FakeTwinCatSession fake) =>
        fake.CallLog.Any(c => c.StartsWith("WritePlcExcludeFromBuild", StringComparison.Ordinal));

    // ---- the .plcproj text -------------------------------------------------------------------

    [Fact]
    public void SetExcluded_AddsOneLine_AndKeepsEverythingElse()
    {
        string changed = PlcCompileItems.SetExcluded(Project, "POUs\\FB_X.TcPOU", true);

        Assert.Equal(Project.Replace(
            "\"POUs\\FB_X.TcPOU\">\r\n      <SubType>Code</SubType>\r\n",
            "\"POUs\\FB_X.TcPOU\">\r\n      <SubType>Code</SubType>\r\n      <ExcludeFromBuild>true</ExcludeFromBuild>\r\n"), changed);
    }

    [Fact]
    public void SetExcluded_OpensASelfClosingItem()
    {
        string changed = PlcCompileItems.SetExcluded(Project, "GVLs\\GVL_A.TcGVL", true);

        Assert.Contains("    <Compile Include=\"GVLs\\GVL_A.TcGVL\">\r\n      <ExcludeFromBuild>true</ExcludeFromBuild>\r\n    </Compile>\r\n", changed);
    }

    [Fact]
    public void SetExcluded_False_ChangesTheValueOnly_AndTheSameValueChangesNothing()
    {
        Assert.Equal(Project.Replace(">true<", ">false<"), PlcCompileItems.SetExcluded(Project, "POUs\\MAIN.TcPOU", false));
        Assert.Same(Project, PlcCompileItems.SetExcluded(Project, "POUs\\MAIN.TcPOU", true));
        Assert.Same(Project, PlcCompileItems.SetExcluded(Project, "POUs\\FB_X.TcPOU", false));
    }

    // ---- the tool ----------------------------------------------------------------------------

    [Theory]
    [InlineData(Fb, "false")]
    [InlineData(Main, "true")]
    public void WithoutExclude_OnlyReads(string path, string flag)
    {
        var fake = Session();

        Assert.StartsWith($"ExcludeFromBuild of POU '{path}': {flag}", Run(fake, null, path));
        Assert.DoesNotContain(fake.CallLog, c => c == "SaveAll()" || c == "LogoutPlc()" || c.StartsWith("Write", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Set_WritesTheItem_KeepsTheByteOrderMark_AndReadsBack(bool bom)
    {
        var fake = Session(bom: bom);

        string result = Run(fake, true);

        Assert.StartsWith($"Set ExcludeFromBuild of POU '{Fb}' to true", result);
        Assert.Equal(bom, File.ReadAllBytes(Plcproj).AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.True(PlcCompileItems.Find(File.ReadAllText(Plcproj), "POUs\\FB_X", null)!.Excluded);
        Assert.True(fake.CallLog.IndexOf("SaveAll()") < fake.CallLog.FindIndex(c => c.StartsWith("WritePlc", StringComparison.Ordinal)));
    }

    [Fact]
    public void Set_ToTheValueItHas_WritesNothing()
    {
        var fake = Session();

        Assert.Contains("already true", Run(fake, true, Main));
        Assert.False(Wrote(fake));
        Assert.DoesNotContain("LogoutPlc()", fake.CallLog);
    }

    [Fact]
    public void Set_NotTakingEffect_IsAnError()
    {
        var fake = Session();
        fake.NoOpMutations.Add("WritePlcExcludeFromBuild");

        Assert.StartsWith($"[Error] ExcludeFromBuild of '{Fb}' reads back false", Run(fake, true));
    }

    [Theory]
    [InlineData("MEMBER", "no file of its own")]
    [InlineData("FOLDER", "not supported")]
    public void MembersAndFolders_AreRefused(string kind, string message)
    {
        var fake = Session();

        string result = Run(fake, true, Fb, kind);

        Assert.StartsWith("[Error]", result);
        Assert.Contains(message, result);
        Assert.False(Wrote(fake));
    }

    [Fact]
    public void AnElementWithoutCompileItem_IsRefused()
    {
        var fake = Session();

        Assert.Contains("has no Compile item", Run(fake, true, Root + "^POUs^FB_Unknown"));
        Assert.False(Wrote(fake));
    }

    // ---- create ------------------------------------------------------------------------------

    [Fact]
    public void Create_WithExcludeFromBuild_SetsTheFlag()
    {
        var fake = Session();
        fake.MissingPlcPaths.Clear();

        string result = new PlcObjectCoordinator(fake).Create("POU", "FUNCTION_BLOCK", Root + "^POUs", "FB_X", excludeFromBuild: true);

        Assert.Contains("to true", result);
        Assert.True(Wrote(fake));
    }

    [Fact]
    public void Create_WhenOnlyTheFlagFails_SaysSo()
    {
        var fake = Session();
        fake.WritePlcExcludeFromBuildThrows = new InvalidOperationException("boom");

        string result = new PlcObjectCoordinator(fake).Create("POU", "FUNCTION_BLOCK", Root + "^POUs", "FB_X", excludeFromBuild: true);

        Assert.Contains("[Error] The element was created, but ExcludeFromBuild was not set: boom", result);
    }

    [Fact]
    public void Create_ExcludeFromBuildOnAMember_IsRefusedBeforeCreating()
    {
        var fake = Session();

        string result = new PlcObjectCoordinator(fake).Create("MEMBER", "METHOD", Fb, "M", excludeFromBuild: true);

        Assert.StartsWith("[Error] excludeFromBuild does not apply", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("Create", StringComparison.Ordinal));
    }

    // ---- others ------------------------------------------------------------------------------

    [Fact]
    public void TaskCreate_WithAnExcludedProgram_IsRefused()
    {
        var fake = Session();

        string result = new PlcTaskCoordinator(fake).Create("Fast", 10, 20, null, "MAIN");

        Assert.StartsWith("[Error] PROGRAM 'MAIN' of PLC 'Plc' is excluded from build", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("CreateRealtimeTask", StringComparison.Ordinal) || c == "LogoutPlc()");
    }

    [Fact]
    public void TaskReference_ToAnExcludedProgram_IsRefused()
    {
        var fake = Session();

        string result = new PlcObjectCoordinator(fake).Create("TASKREF", "PROGRAM", Root + "^PlcTask", "MAIN");

        Assert.StartsWith("[Error] PROGRAM 'MAIN' is excluded from build", result);
    }

    [Fact]
    public void Rename_OfAnExcludedElement_Warns()
    {
        var fake = Session();
        fake.MissingPlcPaths.Add(Root + "^POUs^MAIN2");

        string result = new PlcObjectCoordinator(fake).Rename(Main, "POU", "MAIN2");

        Assert.Contains("[Warn] The element was excluded from build before the rename", result);
    }

    [Fact]
    public void ExpectSymbols_SaysThatTheObjectIsExcluded()
    {
        var fake = Session();
        File.WriteAllText(Path.Combine(_dir, "Sln", "Machine", "Plc.tmc"), "<TcModuleClass><DataTypes/><Modules/></TcModuleClass>");
        fake.PlcProjectXmls.Add(new PlcProjectXml("Machine", Path.Combine(_dir, "Sln", "Machine", "Machine.tsproj"), "Plc",
            $"<TreeItem><PlcProjectDef><ProjectPath>{Plcproj}</ProjectPath><RelativeTmcPath>Plc.tmc</RelativeTmcPath></PlcProjectDef></TreeItem>", null));

        string result = new BuildCoordinator(fake).BuildPlc(null, expectSymbols: ["MAIN.x"]);

        Assert.Contains("MAIN.x (MAIN is excluded from build)", result);
        Assert.DoesNotContain("linkalways", result);
    }
}
