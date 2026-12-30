using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issues #170 / #171: a PLC project added in place lies outside the solution folder, and a solution can hold
/// several PLC projects. Files are found through the project paths the solution stores.
/// </summary>
public sealed class PlcProjectLocationTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ptc-xae-mcp-tests-" + Guid.NewGuid().ToString("N"));

    private string SolutionDir => Path.Combine(_root, "Solution");
    private string Sln => Path.Combine(SolutionDir, "Machine.sln");
    private string OutsidePlc => Path.Combine(_root, "Shared", "PLC", "PLC.plcproj");
    private string InsidePlc => Path.Combine(SolutionDir, "TC", "PLC_Sim", "PLC_Sim.plcproj");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string Write(string path, string content, DateTime? written = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (written is { } time) File.SetLastWriteTimeUtc(path, time);
        return path;
    }

    private static string PlcElement(string name, string relativePath) =>
        $"<Project Name=\"{name}\" PrjFilePath=\"{relativePath}\"/>";

    /// <summary>The outside project "PLC" first, then (optionally) "PLC_Sim" inside the solution folder.</summary>
    private void WriteSolution(bool withInside = true)
    {
        string tsproj = Path.Combine(SolutionDir, "TC", "TC.tsproj");
        string plc = PlcElement("PLC", @"..\..\Shared\PLC\PLC.plcproj") +
                     (withInside ? PlcElement("PLC_Sim", @"PLC_Sim\PLC_Sim.plcproj") : "");
        Write(tsproj, $"<TcSmProject><Project><Plc>{plc}</Plc></Project></TcSmProject>");
        Write(Sln, "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"TC\", \"TC\\TC.tsproj\", \"{X}\"\r\nEndProject\r\n");
        Write(OutsidePlc, "<Project/>");
        if (withInside) Write(InsidePlc, "<Project/>");
    }

    private static string CompileInfo(string plcproj, DateTime written) =>
        Write(Path.Combine(Path.GetDirectoryName(plcproj)!, "_CompileInfo", "a.compileinfo"), "x", written);

    // ---- #170: library tools ----------------------------------------------------------------------------------

    [Fact]
    public void Plcproj_WithAName_IsTheOneTheSolutionNames_AlsoOutsideTheSolutionFolder()
    {
        WriteSolution();

        Assert.Equal(OutsidePlc, LibraryParsing.FindPlcprojNear(Sln, "plc"));
        Assert.Equal(InsidePlc, LibraryParsing.FindPlcprojNear(Sln, "PLC_Sim"));
    }

    [Fact]
    public void Plcproj_WithoutAName_IsThatOfTheXaesFirstPlc_NotTheOnlyFileInTheSolutionFolder()
    {
        WriteSolution();

        Assert.Equal(OutsidePlc, LibraryParsing.FindPlcprojNear(Sln, firstPlcName: "PLC"));
        // The XAE's first PLC has no .plcproj in the solution (a referenced one): no other project's file instead.
        Assert.Null(LibraryParsing.FindPlcprojNear(Sln, firstPlcName: "Referenced"));
        Assert.Contains("Ambiguous", Assert.Throws<InvalidOperationException>(() => LibraryParsing.FindPlcprojNear(Sln)).Message);
    }

    [Fact]
    public void Plcproj_OnlyProjectOutsideTheSolutionFolder_IsFoundWithoutAName()
    {
        WriteSolution(withInside: false);
        Write(Path.Combine(SolutionDir, "Old", "Copy.plcproj"), "<Project/>"); // not part of the solution

        Assert.Equal(OutsidePlc, LibraryParsing.FindPlcprojNear(Sln));
    }

    [Fact]
    public void Plcproj_UnknownNameOrMissingFile_Throws()
    {
        WriteSolution();

        Assert.Contains("PLC_Sim", Assert.Throws<InvalidOperationException>(() => LibraryParsing.FindPlcprojNear(Sln, "Other")).Message);
        File.Delete(OutsidePlc);
        Assert.Contains("does not exist", Assert.Throws<InvalidOperationException>(() => LibraryParsing.FindPlcprojNear(Sln, "PLC")).Message);
    }

    [Fact]
    public void Plcproj_OfAnIndependentProjectFile_IsResolvedThroughTheXti()
    {
        WriteSolution();
        string tsprojDir = Path.Combine(SolutionDir, "TC");
        Write(Path.Combine(tsprojDir, "TC.tsproj"), "<TcSmProject><Project><Plc><Project File=\"PLC.xti\"/></Plc></Project></TcSmProject>");
        Write(Path.Combine(tsprojDir, "_Config", "PLC", "PLC.xti"),
            $"<TcSmItem>{PlcElement("PLC", @"..\..\..\..\Shared\PLC\PLC.plcproj")}</TcSmItem>");

        Assert.Equal(OutsidePlc, LibraryParsing.FindPlcprojNear(Sln, "PLC"));
    }

    // ---- #171: compile artifacts ------------------------------------------------------------------------------

    [Fact]
    public void BuildOfOneProject_IsJudgedByItsOwnCompileInfo()
    {
        WriteSolution();
        CompileInfo(InsidePlc, T0.AddMinutes(-10));
        string own = CompileInfo(OutsidePlc, T0.AddSeconds(5));

        var artifact = CompileArtifacts.FindNewest(
            PlcSourceFiles.BuildDirectories(Sln, @"..\Shared\PLC\PLC.plcproj"), T0.AddMinutes(1));

        Assert.Equal(own, artifact?.Path);
        Assert.Null(BuildTruth.FailureReason(0, "0 errors, 0 warnings", artifact, T0, expectsPlcCompile: true));
    }

    [Fact]
    public void BuildOfOneProject_DoesNotTakeAnotherProjectsFreshCompileInfo()
    {
        WriteSolution();
        CompileInfo(InsidePlc, T0.AddSeconds(5));
        string own = CompileInfo(OutsidePlc, T0.AddMinutes(-10));

        // Named by file only, as a fallback for a build context whose path does not resolve.
        var artifact = CompileArtifacts.FindNewest(PlcSourceFiles.BuildDirectories(Sln, "PLC.plcproj"), T0.AddMinutes(1));

        Assert.Equal(own, artifact?.Path);
        Assert.Contains("stale", BuildTruth.FailureReason(0, "0 errors, 0 warnings", artifact, T0, expectsPlcCompile: true));
    }

    [Fact]
    public void ProjectWithoutCompileInfo_IsNotFailedForAnOldTmc()
    {
        WriteSolution();
        CompileInfo(InsidePlc, T0.AddMinutes(-10));
        string tmc = Write(Path.ChangeExtension(OutsidePlc, ".tmc"), "x", T0.AddMinutes(-10));

        var artifact = CompileArtifacts.FindNewest(
            PlcSourceFiles.BuildDirectories(Sln, @"..\Shared\PLC\PLC.plcproj"), T0.AddMinutes(1));

        Assert.Equal(tmc, artifact?.Path);
        Assert.Null(BuildTruth.FailureReason(0, "0 errors, 0 warnings", artifact, T0, expectsPlcCompile: true));
    }

    [Fact]
    public void SearchDirectories_AddTheOutsideProjects_WithoutNesting()
    {
        WriteSolution();

        Assert.Equal([SolutionDir, Path.GetDirectoryName(OutsidePlc)!], PlcSourceFiles.SearchDirectories(Sln));
    }

    [Fact]
    public void BuildDirectories_BarePlcproj_IncludeTheGeneratedWrapper()
    {
        string plcproj = Write(Path.Combine(_root, "Lib", "Lib.plcproj"), "<Project/>");
        string sln = SolutionFile.ResolveSolution(plcproj);
        try
        {
            Assert.Equal([Path.GetDirectoryName(plcproj)!, Path.GetDirectoryName(sln)!],
                PlcSourceFiles.BuildDirectories(sln, plcproj));
        }
        finally { Directory.Delete(Path.GetDirectoryName(sln)!, recursive: true); }
    }

    // ---- release check ----------------------------------------------------------------------------------------

    [Fact]
    public void ReleaseCheck_SeesCompileInfoOfAProjectOutsideTheSolutionFolder()
    {
        WriteSolution(withInside: false);
        Write(Path.Combine(Path.GetDirectoryName(OutsidePlc)!, "MAIN.TcPOU"), "x", T0);
        File.SetLastWriteTimeUtc(OutsidePlc, T0);
        CompileInfo(OutsidePlc, T0.AddMinutes(5));

        var facts = SolutionFileScan.Scan(Sln);

        Assert.Equal(T0.AddMinutes(5), facts.NewestCompileInfoUtc);
        Assert.Equal(T0, facts.NewestSourceUtc);
    }

    [Fact]
    public void ReleaseCheck_ANewerBuildOfAnotherProject_DoesNotHideAChangedSource()
    {
        WriteSolution();
        File.SetLastWriteTimeUtc(OutsidePlc, T0);
        File.SetLastWriteTimeUtc(InsidePlc, T0);
        CompileInfo(OutsidePlc, T0.AddMinutes(1));
        string changed = Write(Path.Combine(Path.GetDirectoryName(OutsidePlc)!, "MAIN.TcPOU"), "x", T0.AddMinutes(2));
        CompileInfo(InsidePlc, T0.AddMinutes(3));

        var item = ReleaseCheckCoordinator.EvaluateBuild(new ReleaseCheckCoordinator.ComFacts { ErrorList = [] }, SolutionFileScan.Scan(Sln));

        Assert.Equal(Light.Yellow, item.Light);
        Assert.Contains(changed, item.Summary);
    }

    // ---- the same defect elsewhere ----------------------------------------------------------------------------

    [Fact]
    public void ProjectFolder_ByTreeName()
    {
        WriteSolution();

        Assert.Equal(Path.GetDirectoryName(OutsidePlc), PlcSourceFiles.ProjectFolder(Sln, "PLC"));
        Assert.Null(PlcSourceFiles.ProjectFolder(Sln, "Other"));
    }

    [Fact]
    public void BootFiles_IncludeThoseOfProjectsOutsideTheSolutionFolder()
    {
        WriteSolution();
        Write(Path.Combine(Path.GetDirectoryName(OutsidePlc)!, "_Boot", "Plc", "Port_851.app"), "x", T0);

        var files = PlcSourceFiles.BootFileTimes(Sln);

        Assert.Equal(T0, Assert.Single(files).Value);
    }

    [Fact]
    public void SnapshotTmc_IsSearchedInProjectsOutsideTheSolutionFolder()
    {
        WriteSolution(withInside: false);
        string tmc = Write(Path.Combine(Path.GetDirectoryName(OutsidePlc)!, "_Boot", "Plc", "Port_851.tmc"), "x");

        Assert.Equal(tmc, PersistentSnapshotCoordinator.FindTmc(PlcSourceFiles.SearchDirectories(Sln), 851).Path);
    }
}
