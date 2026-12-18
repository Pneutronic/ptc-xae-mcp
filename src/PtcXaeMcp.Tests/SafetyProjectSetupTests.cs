using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issue #140: adding an existing safety project, its target system and the physical device of a hardware alias
/// device — the COM-free parts (file readers, dialog-path match, argument checks) and the coordinator with a fake session.
/// </summary>
public sealed class SafetyProjectSetupTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ptc-safety-setup-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Safety", "TemplateProject");

    private string Write(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ---- TargetSystemConfig.xml ------------------------------------------------------------------------------

    [Fact]
    public void ReadTargetSystem_UnlinkedTemplate_HasNoDevice()
    {
        var t = SafetyProjectSetup.ReadTargetSystem(Path.Combine(FixtureDir, "TargetSystemConfig.xml"));
        Assert.Equal("HSafetyPLC", t.Type);
        Assert.Null(t.SubType);
        Assert.Null(t.ObjectId);
        Assert.Null(t.ObjectName);
        Assert.False(t.IsExternal);
        Assert.Equal("1", t.FsoeAddress);
    }

    [Fact]
    public void ReadTargetSystem_Linked_ReadsDeviceAndAddress()
    {
        string path = Write("TargetSystemConfig.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <TargetSystemConfig Crc="1" Version="1.5">
              <TargetSystemType>HSafetyPLC</TargetSystemType>
              <TargetSystemSubType>EL6910</TargetSystemSubType>
              <IsExternalDevice>false</IsExternalDevice>
              <TargetSystemObjectId>50462722</TargetSystemObjectId>
              <TargetSystemObjectName>Term 2 (EL6910)</TargetSystemObjectName>
              <FSOEAddress>1</FSOEAddress>
              <AmsNetID>192.168.0.1.2.1</AmsNetID>
              <AmsPort>1002</AmsPort>
            </TargetSystemConfig>
            """);
        var t = SafetyProjectSetup.ReadTargetSystem(path);
        Assert.Equal("EL6910", t.SubType);
        Assert.Equal(0x03020002L, t.ObjectId);
        Assert.Equal("Term 2 (EL6910)", t.ObjectName);
        Assert.Equal("1002", t.AmsPort);
    }

    [Fact]
    public void ReadTargetSystem_WrongFile_Throws()
    {
        string path = Write("other.xml", "<Project />");
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyProjectSetup.ReadTargetSystem(path));
        Assert.Contains("TargetSystemConfig", ex.Message, StringComparison.Ordinal);
    }

    // ---- .sds ----------------------------------------------------------------------------------------------------

    [Fact]
    public void ReadHardwareAlias_ReadsObjectId()
    {
        string path = Write("SI_Test.sds", """
            <?xml version="1.0" encoding="utf-8"?>
            <SafetyDeviceDesc Crc="1" FileFormatVersion="1.9">
              <AliasDeviceType><Type>4</Type><SubType>190</SubType><VendorId>2</VendorId></AliasDeviceType>
              <SDSID>3</SDSID>
              <SafetyAliasDevice>
                <ObjectId>50921473</ObjectId>
                <LinkingMode>Automatic</LinkingMode>
                <ConnectionType>FSoE</ConnectionType>
                <SafeAddress>0</SafeAddress>
              </SafetyAliasDevice>
            </SafetyDeviceDesc>
            """);
        var a = SafetyProjectSetup.ReadHardwareAlias(path);
        Assert.Equal(4, a.Type);
        Assert.Equal(190, a.SubType);
        Assert.Equal(0x03090001L, a.ObjectId);
        Assert.Equal("Automatic", a.LinkingMode);
        Assert.Equal("FSoE", a.ConnectionType);
    }

    [Fact]
    public void ReadHardwareAlias_StandardAliasDevice_IsRefused()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            SafetyProjectSetup.ReadHardwareAlias(Path.Combine(FixtureDir, "TwinSafeGroup1", "Alias Devices", "Run.sds")));
        Assert.Contains("standard alias device", ex.Message, StringComparison.Ordinal);
    }

    // ---- ObjectId -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("#x03020002", 0x03020002L)]
    [InlineData("0x03090001", 0x03090001L)]
    [InlineData("50462722", 50462722L)]
    [InlineData(" #x0000000A ", 10L)]
    public void ParseObjectId_Forms(string text, long expected) =>
        Assert.Equal(expected, SafetyProjectSetup.ParseObjectId(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#xZZ")]
    [InlineData("abc")]
    public void ParseObjectId_Invalid_IsNull(string? text) => Assert.Null(SafetyProjectSetup.ParseObjectId(text));

    [Fact]
    public void FormatObjectId_IsSystemManagerForm() => Assert.Equal("#x03020002", SafetyProjectSetup.FormatObjectId(0x03020002));

    // ---- I/O paths and the editor's dialogs ------------------------------------------------------------------------------

    [Theory]
    [InlineData("TIID^Device 1 (EtherCAT)^Term 2 (EL6910)", 3)]
    [InlineData(" TIID ^ Device 1 (EtherCAT) ^ Term 1 (EK1100) ^ Term 2 (EL6910) ", 4)]
    public void SplitIoPath_Valid(string path, int segments)
    {
        var parts = SafetyProjectSetup.SplitIoPath(path, "ioDevice", out string? error);
        Assert.Null(error);
        Assert.Equal(segments, parts!.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("TIID^Device 1 (EtherCAT)")]
    [InlineData("TIPC^Plc")]
    [InlineData("TIID^^Term 2")]
    public void SplitIoPath_Invalid(string path)
    {
        Assert.Null(SafetyProjectSetup.SplitIoPath(path, "ioDevice", out string? error));
        Assert.Contains("ioDevice", error, StringComparison.Ordinal);
    }

    private static List<SafetyDialogNode> Tree(params string[] paths) =>
        paths.Select(p => new SafetyDialogNode(p.Split('>').Select(s => s.Trim()).ToList())).ToList();

    private static IReadOnlyList<string> Io(string path) => SafetyProjectSetup.SplitIoPath(path, "ioDevice", out _)!;

    // The target-system dialog keeps the couplers (live 4026.22, localized root levels).
    [Fact]
    public void MatchDialogNode_TargetDialog_WithCoupler()
    {
        var nodes = Tree("I/O", "I/O > Devices", "I/O > Devices > Device 1 (EtherCAT)",
            "I/O > Devices > Device 1 (EtherCAT) > Term 1 (EK1100)",
            "I/O > Devices > Device 1 (EtherCAT) > Term 1 (EK1100) > Term 2 (EL6910)",
            "I/O > Devices > Device 1 (EtherCAT) > Term 1 (EK1100) > Term 6 (EL6910)");
        var hit = SafetyProjectSetup.MatchDialogNode(nodes, Io("TIID^Device 1 (EtherCAT)^Term 1 (EK1100)^Term 6 (EL6910)"), out string? error);
        Assert.Null(error);
        Assert.Equal("Term 6 (EL6910)", hit!.Path[^1]);
    }

    // The channel dialog of an alias device lists the terminals without their coupler.
    [Fact]
    public void MatchDialogNode_ChannelDialog_WithoutCoupler()
    {
        var nodes = Tree("E/A", "E/A > Geräte", "E/A > Geräte > Device 1 (EtherCAT)",
            "E/A > Geräte > Device 1 (EtherCAT) > Term 3 (EL1904)",
            "E/A > Geräte > Device 1 (EtherCAT) > Term 3 (EL1904) > Module 1 (FSOES)",
            "E/A > Geräte > Device 1 (EtherCAT) > Term 4 (EL1904)",
            "E/A > Geräte > Device 1 (EtherCAT) > Term 4 (EL1904) > Module 1 (FSOES)");
        var hit = SafetyProjectSetup.MatchDialogNode(nodes,
            Io("TIID^Device 1 (EtherCAT)^Term 1 (EK1100)^Term 4 (EL1904)^Module 1 (FSOES)"), out string? error);
        Assert.Null(error);
        Assert.Equal(["Device 1 (EtherCAT)", "Term 4 (EL1904)", "Module 1 (FSOES)"], hit!.Path.Skip(2));
    }

    [Fact]
    public void MatchDialogNode_Missing_ListsOffered()
    {
        var nodes = Tree("I/O", "I/O > Devices", "I/O > Devices > Device 1 (EtherCAT)", "I/O > Devices > Device 1 (EtherCAT) > Term 2 (EL6910)");
        Assert.Null(SafetyProjectSetup.MatchDialogNode(nodes, Io("TIID^Device 1 (EtherCAT)^Term 9 (EL6910)"), out string? error));
        Assert.Contains("does not offer", error, StringComparison.Ordinal);
        Assert.Contains("Term 2 (EL6910)", error, StringComparison.Ordinal);
    }

    [Fact]
    public void MatchDialogNode_OtherDevice_DoesNotMatch()
    {
        var nodes = Tree("I/O", "I/O > Devices", "I/O > Devices > Device 2 (EtherCAT)", "I/O > Devices > Device 2 (EtherCAT) > Term 2 (EL6910)");
        Assert.Null(SafetyProjectSetup.MatchDialogNode(nodes, Io("TIID^Device 1 (EtherCAT)^Term 2 (EL6910)"), out _));
    }

    [Fact]
    public void MatchDialogNode_Ambiguous_IsRefused()
    {
        // Two couplers with a terminal of the same name: without the couplers the dialog cannot tell them apart.
        var nodes = Tree("I/O", "I/O > Devices", "I/O > Devices > Device 1 (EtherCAT)",
            "I/O > Devices > Device 1 (EtherCAT) > Term 3 (EL1904)",
            "I/O > Devices > Device 1 (EtherCAT) > Term 3 (EL1904)");
        Assert.Null(SafetyProjectSetup.MatchDialogNode(nodes, Io("TIID^Device 1 (EtherCAT)^Box 1 (EK1100)^Term 3 (EL1904)"), out string? error));
        Assert.Contains("2 times", error, StringComparison.Ordinal);
    }

    // ---- argument checks --------------------------------------------------------------------------------------------

    [Fact]
    public void CheckNotInSolution_NameOrPathTaken()
    {
        var existing = new[] { ("Safety1", (string?)@"C:\a\Safety1\Safety1.splcproj") };
        Assert.Contains("named", SafetyProjectSetup.CheckNotInSolution("safety1", @"C:\b\x.splcproj", existing), StringComparison.Ordinal);
        Assert.Contains("already in the solution as", SafetyProjectSetup.CheckNotInSolution("Other", @"C:\a\Safety1\Safety1.splcproj", existing), StringComparison.Ordinal);
        Assert.Null(SafetyProjectSetup.CheckNotInSolution("Other", @"C:\b\Other.splcproj", existing));
    }

    [Theory]
    [InlineData("EL6910", true)]
    [InlineData("AX891x", true)]
    [InlineData("EL 6910", false)]
    [InlineData("", false)]
    [InlineData("EL6910;rm", false)]
    public void CheckTargetType(string type, bool ok) =>
        Assert.Equal(ok, SafetyProjectSetup.CheckTargetType(type) is null);

    [Fact]
    public void CheckExistingProjectPath_OnlySplcproj()
    {
        Assert.NotNull(SafetyProjectSetup.CheckExistingProjectPath(Write("x.plcproj", "<Project />")));
        Assert.Null(SafetyProjectSetup.CheckExistingProjectPath(Path.Combine(FixtureDir, "TemplateProject.splcproj")));
    }

    // ---- coordinator with a fake session ------------------------------------------------------------------------------

    private static FakeTwinCatSession Open() => new() { IsConnected = true, SolutionOpen = true };

    [Theory]
    [InlineData("SIDEWAYS")]
    [InlineData("")]
    public void AddExistingProject_BadMode_DoesNotTouchSession(string mode)
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).AddExistingProject(Path.Combine(FixtureDir, "TemplateProject.splcproj"), mode);
        Assert.StartsWith("[Error]", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void AddExistingProject_Valid_PassesMode()
    {
        var fake = Open();
        string path = Path.Combine(FixtureDir, "TemplateProject.splcproj");
        string result = new SafetyCoordinator(fake).AddExistingProject(path, "in_place");
        Assert.Equal("(fake add safety project)", result);
        Assert.Contains($"SafetyProjectAddExisting(path={Path.GetFullPath(path)},mode=InPlace)", fake.CallLog);
    }

    [Fact]
    public void AddExistingProject_NoSolution_IsError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AddExistingProject(Path.Combine(FixtureDir, "TemplateProject.splcproj"), "COPY"));
        Assert.Empty(fake.CallLog);
    }

    [Theory]
    [InlineData("KEEP", "False")]
    [InlineData("delete", "True")]
    [InlineData(null, "")]
    public void TargetSystem_PreviousProcessImage_IsPassed(string? choice, string expected)
    {
        var fake = Open();
        new SafetyCoordinator(fake).TargetSystem(null, "EL6910", "TIID^Device 1 (EtherCAT)^Term 2 (EL6910)", choice);
        Assert.Contains($"SafetyTargetSystem(project=,type=EL6910,io=TIID^Device 1 (EtherCAT)^Term 2 (EL6910),deletePrevious={expected})", fake.CallLog);
    }

    [Theory]
    [InlineData(null, "EL 6910", null, null)]
    [InlineData(null, null, "Term 2", null)]
    [InlineData("  ", null, null, null)]
    [InlineData(null, null, null, "MAYBE")]
    public void TargetSystem_Invalid_DoesNotTouchSession(string? project, string? type, string? io, string? previous)
    {
        var fake = Open();
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).TargetSystem(project, type, io, previous));
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void TargetSystem_ReadOnly_CallsSession()
    {
        var fake = Open();
        Assert.Equal("(fake target system)", new SafetyCoordinator(fake).TargetSystem(null, null, null));
        Assert.Single(fake.CallLog);
    }

    [Fact]
    public void TargetSystem_SessionThrows_IsError()
    {
        var fake = Open();
        fake.SafetyTargetSystemThrows = new InvalidOperationException("Read-back does not match.");
        Assert.Equal("[Error] Read-back does not match.", new SafetyCoordinator(fake).TargetSystem(null, "EL6910", null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AliasDeviceIo_BlankAlias_IsError(string alias)
    {
        var fake = Open();
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AliasDevicePhysical(null, alias, null));
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void AliasDeviceIo_BadPath_IsError()
    {
        var fake = Open();
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AliasDevicePhysical(null, "SI_EStop", "Term 3 (EL1904)"));
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void AliasDeviceIo_Valid_Delegates()
    {
        var fake = Open();
        string result = new SafetyCoordinator(fake).AliasDevicePhysical(" P1 ", " SI_EStop ", "TIID^Device 1 (EtherCAT)^Term 3 (EL1904)^Module 1 (FSOES)");
        Assert.Equal("(fake alias physical)", result);
        Assert.Contains("SafetyAliasDevicePhysical(project=P1,alias=SI_EStop,io=TIID^Device 1 (EtherCAT)^Term 3 (EL1904)^Module 1 (FSOES))", fake.CallLog);
    }

    [Fact]
    public void AliasDeviceIo_NoSafetyProject_IsError()
    {
        var fake = Open();
        fake.SafetyAliasDevicePhysicalResult = "No TwinCAT Safety project (.splcproj) found in the open solution.";
        Assert.StartsWith("[Error]", new SafetyCoordinator(fake).AliasDevicePhysical(null, "SI_EStop", null));
    }
}
