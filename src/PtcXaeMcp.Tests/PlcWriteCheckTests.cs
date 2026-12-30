using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>Issue #179: save_project proves PLC objects written by this server by comparing the file with the XAE.</summary>
public sealed class PlcWriteCheckTests : IDisposable
{
    private const string Node = "TIPC^PLC^PLC Projekt";
    private const string Main = Node + "^POUs^MAIN";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ptc-xae-mcp-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _sln;
    private readonly string _pou;

    public PlcWriteCheckTests()
    {
        // The layout of a real project: an independent PLC project file whose path is relative to itself.
        _sln = Write("M.sln", "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"TC\", \"TC\\TC.tsproj\", \"{X}\"\r\nEndProject\r\n");
        Write(@"TC\TC.tsproj", "<TcSmProject><Project><Plc><Project File=\"PLC.xti\"/></Plc></Project></TcSmProject>");
        Write(@"TC\_Config\PLC\PLC.xti", "<TcSmItem><Project Name=\"PLC\" PrjFilePath=\"..\\..\\PLC\\PLC.plcproj\"/></TcSmItem>");
        Write(@"TC\PLC\PLC.plcproj", "<Project><ItemGroup><Compile Include=\"POUs\\MAIN.TcPOU\"/></ItemGroup></Project>");
        _pou = Write(@"TC\PLC\POUs\MAIN.TcPOU", Pou("x := 1;"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Write(string relative, string content)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Pou(string body) =>
        $"<TcPlcObject><POU Name=\"MAIN\"><Declaration>PROGRAM MAIN</Declaration><Implementation><ST>{body}</ST></Implementation></POU></TcPlcObject>";

    private FakeTwinCatSession Session(string xaeBody)
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ActiveSlnPath = _sln };
        fake.PlcTreeProjects.Add(new PlcProjectRef("PLC", "PLC Projekt", Node));
        fake.PlcObjectSections[@"PLC|POUs\MAIN.TcPOU"] = [new("decl", "PROGRAM MAIN"), new("impl", xaeBody)];
        fake.PouBodiesByPath[Main] = new PouBody("PROGRAM MAIN", "x := 1;", "ST");
        return fake;
    }

    [Fact]
    public void WrittenObjectThatIsNotInTheFile_IsAnErrorNamingTheFile_AndStaysPending()
    {
        var fake = Session("x := 2;");
        fake.WritePouBody(Main, null, "x := 2;");

        string result = new LifecycleCoordinator(fake).SaveProject();

        Assert.StartsWith("[Error] The save did NOT write PLC changes to disk", result);
        Assert.Contains(_pou, result);
        Assert.Equal([Main], fake.PlcWrites.Snapshot());

        File.WriteAllText(_pou, Pou("x := 2;"));
        Assert.StartsWith("Saved", new LifecycleCoordinator(fake).SaveProject());
        Assert.Empty(fake.PlcWrites.Snapshot());
    }

    [Fact]
    public void WrittenMember_IsComparedThroughTheFileOfItsObject()
    {
        var fake = Session("x := 2;");
        fake.PlcWrites.Add(Main + "^Actions^A_Run");

        Assert.Contains("MAIN.TcPOU", new LifecycleCoordinator(fake).SaveProject());
    }

    [Fact]
    public void WrittenObjectThatReachedTheFile_IsReportedAsCompared()
    {
        var fake = Session("x := 1;");
        fake.WritePouBody(Main, null, "x := 1;");

        string result = new LifecycleCoordinator(fake).SaveProject();

        Assert.StartsWith("Saved", result);
        Assert.Contains("1 file(s) hold the same text as the XAE", result);
    }

    [Fact]
    public void NothingWritten_ReadsNoObject()
    {
        var fake = Session("x := 2;");

        Assert.StartsWith("Saved", new LifecycleCoordinator(fake).SaveProject());
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("ReadPlcObjectSections", StringComparison.Ordinal));
    }

    [Fact]
    public void ObjectThatNoLongerExists_IsForgotten_AnUnmappedOneIsAWarning()
    {
        var fake = Session("x := 1;");
        fake.PlcWrites.Add(Node + "^POUs^Gone");
        fake.PlcWrites.Add(Node + "^POUs^New");
        fake.MissingPlcPaths.Add(Node + "^POUs^Gone");

        string result = new LifecycleCoordinator(fake).SaveProject();

        Assert.Contains("[Warn] Not compared", result);
        Assert.Contains("^New", result);
        Assert.DoesNotContain("^Gone", result);
        Assert.Equal([Node + "^POUs^New"], fake.PlcWrites.Snapshot());
    }

    [Fact]
    public void ClosingTheProject_ForgetsTheWrites()
    {
        var fake = Session("x := 2;");
        fake.WritePouBody(Main, null, "x := 2;");

        new LifecycleCoordinator(fake).CloseProject(saveFirst: false);

        Assert.Empty(fake.PlcWrites.Snapshot());
    }

    [Fact]
    public void FailedSaveCommandWithoutDocuments_IsAnError() =>
        Assert.StartsWith("[Error]", SaveProjectReport.Message("a.sln", [], ["File.SaveAll: not available"]));
}
