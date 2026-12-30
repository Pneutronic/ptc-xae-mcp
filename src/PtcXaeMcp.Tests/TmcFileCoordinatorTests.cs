using System.Text;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>twincat_add_tmc_file with the fake session and a .tsproj on disk.</summary>
public sealed class TmcFileCoordinatorTests : IDisposable
{
    private const string ClassGuid = "{AAAAAAAA-0000-0000-0000-000000000001}";
    private const string OtherGuid = "{BBBBBBBB-0000-0000-0000-000000000002}";

    private const string Tsproj =
        "<?xml version=\"1.0\"?>\r\n<TcSmProject>\r\n\t<Project>\r\n\t\t<System>\r\n\t\t\t<Tasks>\r\n\t\t\t</Tasks>\r\n\t\t</System>\r\n\t</Project>\r\n</TcSmProject>\r\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ptc-tmc-{Guid.NewGuid():N}");
    private readonly string _project;
    private readonly string _tsproj;
    private readonly FakeTwinCatSession _fake;

    public TmcFileCoordinatorTests()
    {
        _project = Path.Combine(_root, "Proj");
        Directory.CreateDirectory(_project);
        Directory.CreateDirectory(Path.Combine(_root, "Other"));
        _tsproj = Path.Combine(_project, "Proj.tsproj");
        File.WriteAllText(_tsproj, Tsproj);
        string sln = Path.Combine(_root, "Proj.sln");
        File.WriteAllText(sln, "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"Proj\", \"Proj\\Proj.tsproj\", \"{1}\"\r\nEndProject\r\n");
        _fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ActiveSlnPath = sln };
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Class(string name, string guid, string text = "a") =>
        $"<DataType><Name GUID=\"{guid}\">{name}</Name><EventId><Name Id=\"1\">A</Name><DisplayName>{text}</DisplayName></EventId>" +
        "<EventId><Name Id=\"2\">B</Name></EventId></DataType>";

    private static string Fb(string name, string guid = OtherGuid) =>
        $"<DataType><Name GUID=\"{guid}\">{name}</Name><SubItem><Name>n</Name><Type>INT</Type></SubItem>" +
        "<Properties><Property><Name>PouType</Name><Value>FunctionBlock</Value></Property></Properties></DataType>";

    private string Tmc(string folder, string types, string name = "Events")
    {
        string path = Path.Combine(_root, folder, name + ".tmc");
        File.WriteAllText(path, $"<TcModuleClass><DataTypes>{types}</DataTypes></TcModuleClass>");
        return path;
    }

    private string Add(string path) => new TmcFileCoordinator(_fake).Add(path);

    private bool Touched() => File.ReadAllText(_tsproj) != Tsproj
                              || _fake.CallLog.Any(c => c == "LogoutPlc()" || c.StartsWith("AddTypeSystemTmcFile", StringComparison.Ordinal));

    [Fact]
    public void Add_FileInTheProjectFolder_EntersIt_AndReadsTheClassesBack()
    {
        string result = Add(Tmc("Proj", Class("Valve", ClassGuid)));

        result.Should().StartWith("Added 'Events.tmc' as AdditionalTmcFile 'Events'").And.Contain($"Valve {ClassGuid} (2 event(s))")
            .And.Contain("TC_EVENT_CLASSES").And.NotContain("Copied");
        TsprojTmcFiles.Read(File.ReadAllText(_tsproj)).Should().Equal(new TsprojTmcEntry("Events", "Events.tmc"));
        _fake.CallLog.Should().ContainInOrder("ReadTypeSystemXml()", "LogoutPlc()", "AddTypeSystemTmcFile(Events,Events.tmc)", "ReadTypeSystemXml()");
    }

    [Fact]
    public void Add_FileFromElsewhere_IsCopied_AndSaid()
    {
        string source = Tmc("Other", Class("Valve", ClassGuid));

        Add(source).Should().StartWith($"Copied '{source}' to '{Path.Combine(_project, "Events.tmc")}'");
        File.ReadAllBytes(Path.Combine(_project, "Events.tmc")).Should().Equal(File.ReadAllBytes(source));
    }

    [Fact]
    public void Add_OtherContentUnderThatNameInTheProjectFolder_IsNotOverwritten()
    {
        string existing = Tmc("Proj", Class("Old", OtherGuid));
        string before = File.ReadAllText(existing);

        Add(Tmc("Other", Class("Valve", ClassGuid))).Should().StartWith("[Error]").And.Contain("not overwritten");

        File.ReadAllText(existing).Should().Be(before);
        Touched().Should().BeFalse();
    }

    [Fact]
    public void Add_TheSameFileAgain_ChangesNothing()
    {
        string source = Tmc("Other", Class("Valve", ClassGuid));
        Add(source);
        string after = File.ReadAllText(_tsproj);
        _fake.CallLog.Clear();

        Add(source).Should().StartWith("Already entered").And.Contain("Nothing was changed.");
        Add(Path.Combine(_project, "Events.tmc")).Should().StartWith("Already entered");

        File.ReadAllText(_tsproj).Should().Be(after);
        _fake.CallLog.Should().NotContain("LogoutPlc()");
    }

    [Theory]
    [InlineData("<TcModuleClass><DataTypes/></TcModuleClass>", "declares no data type")]
    [InlineData("<Other/>", "no TcModuleClass root")]
    [InlineData("<TcModuleClass>", "cannot be read")]
    public void Add_NoTmc_IsRefused(string content, string expected)
    {
        string path = Path.Combine(_project, "Bad.tmc");
        File.WriteAllText(path, content);

        Add(path).Should().StartWith("[Error]").And.Contain(expected);
        Add(Path.Combine(_project, "Missing.tmc")).Should().Contain("does not exist");
        Touched().Should().BeFalse();
    }

    [Theory]
    [InlineData("guid")]
    [InlineData("class-name")]
    [InlineData("project-type-name")]
    public void Add_Collision_IsRefused(string kind)
    {
        _fake.TypeSystem.Add(kind switch
        {
            "guid" => Class("Something", ClassGuid),
            "class-name" => Class("Valve", OtherGuid),
            _ => $"<DataType><Name GUID=\"{OtherGuid}\" PersistentType=\"true\">Valve</Name><SubItem><Name>n</Name><Type>INT</Type></SubItem></DataType>",
        });

        Add(Tmc("Other", Class("Valve", ClassGuid))).Should().StartWith("[Error]").And.Contain("cannot be added").And.Contain("Nothing was changed.");

        Touched().Should().BeFalse();
        File.Exists(Path.Combine(_project, "Events.tmc")).Should().BeFalse();
    }

    [Fact]
    public void Add_AFunctionBlockNamedLikeTheClass_IsNoCollision()
    {
        _fake.TypeSystem.Add(Fb("Valve"));

        Add(Tmc("Proj", Class("Valve", ClassGuid))).Should().StartWith("Added");
    }

    [Fact]
    public void Add_TypesNotShownAfterReopen_IsAnError_SayingTheEntryStays()
    {
        _fake.TmcTypesNotLoaded = true;

        Add(Tmc("Proj", Class("Valve", ClassGuid))).Should().StartWith("[Error]").And.Contain("is entered in").And.Contain("keeps the entry");
    }

    [Fact]
    public void Add_SessionFails_RemovesTheCopyItMade()
    {
        _fake.AddTmcFileThrows = new InvalidOperationException("reopen failed, restored");

        Add(Tmc("Other", Class("Valve", ClassGuid))).Should().StartWith("[Error] reopen failed").And.Contain("was not added");

        File.Exists(Path.Combine(_project, "Events.tmc")).Should().BeFalse();
    }

    [Theory]
    [InlineData("<System>\n\t\t\t<Tasks/>\n\t\t</System>")]
    [InlineData("<System>\n\t\t\t<TypeSystem>\n\t\t\t\t<AdditionalTmcFile Name=\"A\" File=\"A.tmc\"/>\n\t\t\t</TypeSystem>\n\t\t</System>")]
    [InlineData("<System>\n\t\t\t<TypeSystem/>\n\t\t</System>")]
    public void TsprojAdd_PutsTheEntryLastInSystem_AndKeepsTheRest(string system)
    {
        string xml = "<TcSmProject>\n\t<Project>\n\t\t" + system + "\n\t</Project>\n</TcSmProject>";

        string result = TsprojTmcFiles.Add(xml, "B & C", "B.tmc");

        TsprojTmcFiles.Read(result)[^1].Should().Be(new TsprojTmcEntry("B & C", "B.tmc"));
        var element = System.Xml.Linq.XDocument.Parse(result).Root!.Element("Project")!.Element("System")!;
        element.Elements().Last().Name.LocalName.Should().Be("TypeSystem");
        element.Elements("TypeSystem").Should().ContainSingle();
        result.Should().StartWith("<TcSmProject>\n\t<Project>\n\t\t<System>\n").And.EndWith("</System>\n\t</Project>\n</TcSmProject>");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RewriteClosed_KeepsTheBom_AndRestoresTheFileWhenTheReopenFails(bool bom)
    {
        File.WriteAllText(_tsproj, Tsproj, new UTF8Encoding(bom));
        byte[] original = File.ReadAllBytes(_tsproj);
        var calls = new List<string>();

        TsprojTmcFiles.RewriteClosed(_tsproj, x => TsprojTmcFiles.Add(x, "A", "A.tmc"), () => calls.Add("close"), () => calls.Add("open"));
        File.ReadAllBytes(_tsproj).AsSpan().StartsWith(Encoding.UTF8.Preamble).Should().Be(bom);
        calls.Should().Equal("close", "open");

        File.WriteAllBytes(_tsproj, original);
        int opens = 0;
        Action failing = () => TsprojTmcFiles.RewriteClosed(_tsproj, x => TsprojTmcFiles.Add(x, "A", "A.tmc"), () => { },
            () => { if (opens++ == 0) throw new InvalidOperationException("no load"); });

        failing.Should().Throw<InvalidOperationException>().WithMessage("*no load*restored*reopened*");
        File.ReadAllBytes(_tsproj).Should().Equal(original);
        opens.Should().Be(2);
    }
}
