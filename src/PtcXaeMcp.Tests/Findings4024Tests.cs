using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

// Findings of the test against TwinCAT 3.1.4024.22 (issues #83, #84, #86, #87, #88).
public sealed class Findings4024Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ptc-4024-" + Guid.NewGuid().ToString("N"));

    public Findings4024Tests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string WriteTsproj(string folder, string projectAttributes)
    {
        string dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        string tsproj = Path.Combine(dir, "Machine.tsproj");
        File.WriteAllText(tsproj,
            "<?xml version=\"1.0\"?>\r\n<TcSmProject TcSmVersion=\"1.0\" TcVersion=\"3.1.4024.22\">\r\n" +
            $"\t<Project ProjectGUID=\"{{11111111-2222-3333-4444-555555555555}}\" {projectAttributes}>\r\n\t</Project>\r\n</TcSmProject>\r\n");
        return tsproj;
    }

    // ---- #95: the generated solution is not rewritten while the XAE may hold its own version ------------------

    [Fact]
    public void ResolveSolution_KeepsASolutionTheXaeRewroteWithThePlatform()
    {
        string tsproj = WriteTsproj("S1", "Target64Bit=\"true\"");
        string sln = SolutionFile.ResolveSolution(tsproj);
        try
        {
            // The XAE saved the solution itself: relative project path, its own sections, the x64 platform.
            string relative = Path.GetRelativePath(Path.GetDirectoryName(sln)!, tsproj);
            string xaeText = "Microsoft Visual Studio Solution File, Format Version 12.00\r\n" +
                             $"Project(\"{{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}}\") = \"Machine\", \"{relative}\", \"{{X}}\"\r\nEndProject\r\n" +
                             "Global\r\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n" +
                             "\t\tRelease|TwinCAT RT (x64) = Release|TwinCAT RT (x64)\r\n\tEndGlobalSection\r\nEndGlobal\r\n";
            File.WriteAllText(sln, xaeText);
            var written = File.GetLastWriteTimeUtc(sln);

            Assert.False(SolutionFile.NeedsRewrite(sln, tsproj));
            Assert.Equal(sln, SolutionFile.ResolveSolution(tsproj));
            Assert.Equal(xaeText, File.ReadAllText(sln));
            Assert.Equal(written, File.GetLastWriteTimeUtc(sln));
        }
        finally { Directory.Delete(Path.GetDirectoryName(sln)!, recursive: true); }
    }

    [Fact]
    public void NeedsRewrite_MissingOtherProjectOrWrongPlatform()
    {
        string tsproj = WriteTsproj("S2", "Target64Bit=\"true\"");
        string sln = Path.Combine(_root, "gen", "Machine.sln");
        Directory.CreateDirectory(Path.GetDirectoryName(sln)!);
        Assert.True(SolutionFile.NeedsRewrite(sln, tsproj));

        File.WriteAllText(sln, $"Project(\"{{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}}\") = \"Other\", \"{Path.Combine(_root, "Other.tsproj")}\", \"{{X}}\"\r\nEndProject\r\n");
        Assert.True(SolutionFile.NeedsRewrite(sln, tsproj));

        File.WriteAllText(sln, $"Project(\"{{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}}\") = \"Machine\", \"{tsproj}\", \"{{X}}\"\r\nEndProject\r\n" +
                               "Global\r\n\t\tRelease|TwinCAT RT (x86) = Release|TwinCAT RT (x86)\r\nEndGlobal\r\n");
        Assert.True(SolutionFile.NeedsRewrite(sln, tsproj));

        File.WriteAllText(sln, SolutionFile.SolutionTextFor(tsproj));
        Assert.False(SolutionFile.NeedsRewrite(sln, tsproj));
    }

    // ---- #86: build products of a generated solution are next to the project ----------------------------------

    [Fact]
    public void ContentDirectories_GeneratedSolution_ProjectDirectoryFirst()
    {
        string tsproj = WriteTsproj("A", "Target64Bit=\"true\"");
        string sln = SolutionFile.ResolveSolution(tsproj);
        try
        {
            var dirs = SolutionFile.ContentDirectories(sln);
            Assert.Equal([Path.GetDirectoryName(tsproj)!, Path.GetDirectoryName(sln)!], dirs);
        }
        finally { Directory.Delete(Path.GetDirectoryName(sln)!, recursive: true); }
    }

    [Fact]
    public void ContentDirectories_OrdinarySolution_ItsOwnDirectory() =>
        Assert.Equal([@"C:\Projects\Machine"], SolutionFile.ContentDirectories(@"C:\Projects\Machine\Machine.sln"));

    [Fact]
    public void ReleaseCheckScan_GeneratedSolution_FindsCompileInfoAndBootAppOfTheProject()
    {
        string tsproj = WriteTsproj("B", "Target64Bit=\"true\"");
        string projectDir = Path.GetDirectoryName(tsproj)!;
        Directory.CreateDirectory(Path.Combine(projectDir, "PLC", "_CompileInfo"));
        Directory.CreateDirectory(Path.Combine(projectDir, "PLC", "_Boot", "TwinCAT RT (x64)", "Plc"));
        File.WriteAllText(Path.Combine(projectDir, "PLC", "_CompileInfo", "X.compileinfo"), "x");
        File.WriteAllText(Path.Combine(projectDir, "PLC", "_Boot", "TwinCAT RT (x64)", "Plc", "Port_851.app"), "x");
        File.WriteAllText(Path.Combine(projectDir, "PLC", "MAIN.TcPOU"), "x");
        string sln = SolutionFile.ResolveSolution(tsproj);
        try
        {
            var facts = SolutionFileScan.Scan(sln);
            Assert.Null(facts.Problem);
            Assert.NotNull(facts.NewestCompileInfoUtc);
            Assert.EndsWith("Port_851.app", facts.NewestBootApp);
            Assert.EndsWith("MAIN.TcPOU", facts.NewestSource);
        }
        finally { Directory.Delete(Path.GetDirectoryName(sln)!, recursive: true); }
    }

    [Fact]
    public void CompileArtifact_GeneratedSolution_IsFoundNextToTheProject()
    {
        string tsproj = WriteTsproj("G", "Target64Bit=\"true\"");
        string info = Path.Combine(Path.GetDirectoryName(tsproj)!, "PLC", "_CompileInfo", "Y.compileinfo");
        Directory.CreateDirectory(Path.GetDirectoryName(info)!);
        File.WriteAllText(info, "x");
        string sln = SolutionFile.ResolveSolution(tsproj);
        try
        {
            var found = CompileArtifacts.FindNewest(SolutionFile.ContentDirectories(sln), DateTime.UtcNow);
            Assert.NotNull(found);
            Assert.Equal(info, found.Path);
            Assert.Null(CompileArtifacts.FindNewest([Path.GetDirectoryName(sln)!], DateTime.UtcNow));
        }
        finally { Directory.Delete(Path.GetDirectoryName(sln)!, recursive: true); }
    }

    // ---- #83: the generated solution carries the project's platform -------------------------------------------

    [Theory]
    [InlineData("Target64Bit=\"true\"", true)]
    [InlineData("Target64Bit=\"false\"", false)]
    [InlineData("TargetNetId=\"1.2.3.4.1.1\"", null)]
    public void ReadTarget64Bit_ReadsTheProjectAttribute(string attributes, bool? expected) =>
        Assert.Equal(expected, SolutionFile.ReadTarget64Bit(WriteTsproj(Guid.NewGuid().ToString("N"), attributes)));

    [Fact]
    public void SolutionTextFor_64BitProject_SelectsTwinCatRtX64()
    {
        string text = SolutionFile.SolutionTextFor(WriteTsproj("C", "TargetNetId=\"1.2.3.4.1.1\" Target64Bit=\"true\""));

        Assert.Contains("GlobalSection(SolutionConfigurationPlatforms) = preSolution", text);
        Assert.Contains("\t\tRelease|TwinCAT RT (x64) = Release|TwinCAT RT (x64)", text);
        Assert.Contains(".Release|TwinCAT RT (x64).ActiveCfg = Release|TwinCAT RT (x64)", text);
        Assert.DoesNotContain("(x86)", text);
        Assert.EndsWith("EndGlobal\r\n", text);
        Assert.True(SolutionFile.Classify(text).HasTwinCat);
    }

    [Fact]
    public void SolutionTextFor_64BitStandalonePlcProject_SelectsTwinCatRtX64()
    {
        // A .tspproj opened on CE7 ARMV7 without the section (live, TC 3.1.4026.22).
        string tsproj = WriteTsproj("E", "Target64Bit=\"true\"");
        string tspproj = Path.ChangeExtension(tsproj, ".tspproj");
        File.Move(tsproj, tspproj);
        string text = SolutionFile.SolutionTextFor(tspproj);
        Assert.Contains("\t\tRelease|TwinCAT RT (x64) = Release|TwinCAT RT (x64)", text);
        Assert.True(SolutionFile.NeedsRewrite(Path.ChangeExtension(tspproj, ".sln"), tspproj));
    }

    [Fact]
    public void SolutionTextFor_ProjectWithoutTarget64Bit_HasNoPlatformSection() =>
        Assert.DoesNotContain("Global", SolutionFile.SolutionTextFor(WriteTsproj("D", "TargetNetId=\"1.2.3.4.1.1\"")));

    [Fact]
    public void TsprojOf_GeneratedAndOrdinarySolution()
    {
        string tsproj = WriteTsproj("E", "Target64Bit=\"true\"");
        string generated = SolutionFile.ResolveSolution(tsproj);
        try { Assert.Equal(tsproj, SolutionFile.TsprojOf(generated)); }
        finally { Directory.Delete(Path.GetDirectoryName(generated)!, recursive: true); }

        string sln = Path.Combine(_root, "E.sln");
        File.WriteAllText(sln, "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"Machine\", \"E\\Machine.tsproj\", \"{X}\"\r\nEndProject\r\n");
        Assert.Equal(tsproj, SolutionFile.TsprojOf(sln));
        Assert.Null(SolutionFile.TsprojOf(null));
    }

    [Theory]
    [InlineData("TwinCAT RT (x86)")]
    [InlineData("TwinCAT CE7 (ARMV7)")]
    public void PlatformFit_64BitProject_OnX86OrArm_WarnsAlsoForAnOfflineRemoteTarget(string platform)
    {
        var fit = PlatformFit.Check(new ProjectTargetInfo(platform, "192.168.250.10.1.1", [], ["127.0.0.1.1.1"], ProjectTarget64Bit: true));

        Assert.Equal(PlatformFitKind.Warn, fit.Kind);
        Assert.Contains("Target64Bit=\"true\"", fit.Message);
        Assert.Contains("twincat_set_target(amsNetId='192.168.250.10.1.1', platform='TwinCAT RT (x64)')", fit.Message);
    }

    [Theory]
    [InlineData("TwinCAT RT (x64)", true)]
    [InlineData("TwinCAT RT (x86)", null)]
    [InlineData("TwinCAT RT (x86)", false)]
    public void PlatformFit_MatchingOrUnknownBitness_IsOk(string platform, bool? target64Bit) =>
        Assert.Equal(PlatformFitKind.Ok,
            PlatformFit.Check(new ProjectTargetInfo(platform, "192.168.250.10.1.1", [], [], target64Bit)).Kind);

    // ---- #84: paths the XAE cannot read, and the OK-only "project file missing" notice --------------------------

    [Fact]
    public void Preflight_WarnsAboutXtiPathsLongerThan259Characters()
    {
        string deep = Path.Combine(_root, new string('d', 120), new string('e', 60));
        Directory.CreateDirectory(Path.Combine(deep, "_Config", "IO"));
        File.WriteAllText(Path.Combine(deep, "Machine.tsproj"),
            "<TcSmProject><Project><Io><Device File=\"Device 1 (EtherCAT) with a rather long name of the drive box.xti\" Id=\"1\"/></Io></Project></TcSmProject>");
        string xti = Path.Combine(deep, "_Config", "IO", "Device 1 (EtherCAT) with a rather long name of the drive box.xti");
        File.WriteAllText(xti, "<TcSmItem/>");
        string sln = Path.Combine(_root, "Long.sln");
        File.WriteAllText(sln, $"Project(\"{{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}}\") = \"Machine\", \"{Path.Combine(deep, "Machine.tsproj")}\", \"{{X}}\"\r\nEndProject\r\n");
        Assert.True(xti.Length > FileReferencePreflight.MaxXaePath);

        var report = FileReferencePreflight.Check(sln);

        Assert.Empty(report.Missing);
        string warning = Assert.Single(report.Warnings);
        Assert.Contains($"longer than {FileReferencePreflight.MaxXaePath} characters", warning);
        Assert.Contains($"Longest ({xti.Length} characters): {xti}", warning);
    }

    [Fact]
    public void Preflight_ShortPaths_NoWarning()
    {
        string tsproj = WriteTsproj("F", "Target64Bit=\"true\"");
        string sln = Path.Combine(_root, "F.sln");
        File.WriteAllText(sln, $"Project(\"{{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}}\") = \"Machine\", \"{tsproj}\", \"{{X}}\"\r\nEndProject\r\n");
        Assert.Empty(FileReferencePreflight.Check(sln).Warnings);
    }

    private static readonly string[] MissingFileTexts =
    [
        "At least one project file missing! Conflict must be resolved before activation",
        "Item 'Box 1 (AX8206)' File 'C:\\x\\Box 1.xti'",
    ];

    [Fact]
    public void Classifier_ProjectFileMissingNotice_WithOnlyOk_IsNotDestructive() =>
        Assert.Equal(XaeDialogClass.Unknown, XaeDialogClassifier.Classify("TcXaeShell", MissingFileTexts, ["OK"]));

    [Fact]
    public void Classifier_ProjectFileMissingNotice_WithAnotherButton_StaysDestructive()
    {
        Assert.Equal(XaeDialogClass.KnownDestructive, XaeDialogClassifier.Classify("TcXaeShell", MissingFileTexts, ["OK", "Cancel"]));
        Assert.Equal(XaeDialogClass.KnownDestructive, XaeDialogClassifier.Classify("TcXaeShell", MissingFileTexts));
    }

    [Fact]
    public void Classifier_OtherActivationDialogWithOnlyOk_StaysDestructive() =>
        Assert.Equal(XaeDialogClass.KnownDestructive,
            XaeDialogClassifier.Classify("TcXaeShell", ["Activate configuration? Old configurations are overwritten!"], ["OK"]));

    // #97: the Safety notice about a .splcproj from a newer version only reports that it stays unloaded. The wording is
    // paraphrased from the report (German UI); both languages are matched by fragments.
    [Theory]
    [InlineData("Das TwinSAFE-Projekt 'Safety.splcproj' wurde mit einer neueren Version erstellt oder bearbeitet und wird nicht geladen.")]
    [InlineData("The project 'Safety.splcproj' was created or edited with a newer version of TwinSAFE and is not loaded.")]
    // #112: a Safety project that cannot be loaded (alias device type unknown to the installed TwinSAFE/ESI files).
    [InlineData("Fehler beim Erstellen oder Laden des Safety Projekts 'safeX'. AliasDeviceType (Type=Esi | SubType=6946929 [ModuleIdent] | Vendor=2) not supported. Parametername: type")]
    [InlineData("Error while creating or loading the safety project 'safeX'. AliasDeviceType not supported.")]
    public void Classifier_SplcprojNewerVersionNotice_WithOnlyOk_IsNotDestructive(string text)
    {
        Assert.Equal(XaeDialogClass.Unknown, XaeDialogClassifier.Classify("TcXaeShell", [text], ["OK"]));
        Assert.Equal(XaeDialogClass.KnownDestructive, XaeDialogClassifier.Classify("TcXaeShell", [text], ["OK", "Abbrechen"]));
        Assert.Equal(XaeDialogClass.KnownDestructive, XaeDialogClassifier.Classify("TcXaeShell", [text]));
    }

    [Fact]
    public void Classifier_OtherSafetyNoticeWithOnlyOk_StaysDestructive() =>
        Assert.Equal(XaeDialogClass.KnownDestructive,
            XaeDialogClassifier.Classify("TcXaeShell", ["The TwinSAFE project 'Safety.splcproj' will be downloaded to the target."], ["OK"]));

    // ---- #87: ENUM step labels ----------------------------------------------------------------------------------

    private const string AxisStepEnum = """
        {attribute 'qualified_only'}
        {attribute 'strict'}
        TYPE Axis_Step :
        (
            OFF := 0,       // axis off
            HW_READY,
            ENABLING := 16#A,
            ENABLED,
            HALT := 2#10100,
            ERROR := -1
        ) INT;
        END_TYPE
        """;

    [Fact]
    public void EnumParse_ImplicitHexBinaryAndNegativeValues()
    {
        var e = EnumStepLabels.Parse(AxisStepEnum);
        Assert.NotNull(e);
        Assert.Equal("Axis_Step", e.Name);
        Assert.Equal(
            [("OFF", 0L), ("HW_READY", 1L), ("ENABLING", 10L), ("ENABLED", 11L), ("HALT", 20L), ("ERROR", -1L)],
            e.Members);
    }

    [Theory]
    [InlineData("TYPE E : (A := C_START, B) INT; END_TYPE")]
    [InlineData("TYPE S : STRUCT a : INT; END_STRUCT END_TYPE")]
    public void EnumParse_ConstantValueOrNoEnum_IsNull(string declaration) =>
        Assert.Null(EnumStepLabels.Parse(declaration));

    [Fact]
    public void CandidateTypes_QualifiedLabelsThenTheSelectorsType() =>
        Assert.Equal(["Axis_Step", "E_Other"], EnumStepLabels.CandidateTypes(
            ["Axis_Step.OFF", "Axis_Step.HW_READY, Axis_Step.ENABLING", "10..20"],
            "VAR\n\tiActStep : E_Other := E_Other.A; // step\nEND_VAR", "iActStep"));

    private const string Fb = "TIPC^PLC^PLC Project^POUs^FB_NcAxis";
    private const string Dut = "TIPC^PLC^PLC Project^DUTs^Axis_Step";
    private const string FbImplementation =
        "CASE iActStep OF\n\tAxis_Step.OFF:\n\t\t;\n\tAxis_Step.HW_READY:\n\t\tbReady := TRUE;\n\tAxis_Step.ENABLING:\n\t\t;\nEND_CASE";

    private static FakeTwinCatSession EnumFake()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.PouBodiesByPath[Fb] = new PouBody("FUNCTION_BLOCK FB_NcAxis\nVAR\n\tiActStep : Axis_Step;\nEND_VAR", FbImplementation, "ST");
        fake.Pous.Add(new PouEntry(Dut, "Axis_Step", PouKind.Dut, null));
        fake.GvlDeclarationsByPath[Dut] = AxisStepEnum;
        return fake;
    }

    [Fact]
    public void LocateStep_EnumLabel_IsMappedByTheMembersValue()
    {
        var (summary, loc) = new EditorNavigationCoordinator(EnumFake()).LocateStep(Fb, 1, "iActStep");

        Assert.NotNull(loc);
        Assert.Equal(4, loc.Line);
        Assert.Equal("Axis_Step.HW_READY", loc.Label);
        Assert.StartsWith("Located step 1 in", summary);
    }

    [Fact]
    public void LocateStep_EnumValueWithoutBranch_SaysSo()
    {
        var (summary, loc) = new EditorNavigationCoordinator(EnumFake()).LocateStep(Fb, 11, "iActStep");
        Assert.Null(loc);
        Assert.Contains("ENUM Axis_Step read: its member with value 11 (ENABLED) has no branch.", summary);

        (summary, _) = new EditorNavigationCoordinator(EnumFake()).LocateStep(Fb, 99, "iActStep");
        Assert.Contains("ENUM Axis_Step read: no member has the value 99.", summary);
    }

    [Fact]
    public void LocateStep_EnumNotInTheProject_KeepsTheFallbackAndNamesIt()
    {
        var fake = EnumFake();
        fake.Pous.Clear();
        var (summary, loc) = new EditorNavigationCoordinator(fake).LocateStep(Fb, 1, "iActStep");

        Assert.Null(loc);
        Assert.Contains("labels seen: Axis_Step.OFF, Axis_Step.HW_READY, Axis_Step.ENABLING", summary);
        Assert.Contains("No DUT named Axis_Step in this PLC project", summary);
        Assert.EndsWith("use twincat_goto_line.", summary);
    }

    // ---- #88: a PLC not called "PLC" ---------------------------------------------------------------------------

    [Theory]
    [InlineData("PLC", "PLC")]
    [InlineData("SPS_Line", "SPS_Line")]
    [InlineData("SPS_Line Projekt", "SPS_Line")]
    [InlineData("Untitled1 Project", "Untitled1")]
    [InlineData("Machine Instance", "Machine")]
    [InlineData("  ", "")]
    public void PlcProjectName_AnyTipcChildIsAPlc(string node, string expected) =>
        Assert.Equal(expected, TwinCatEnvironmentProbe.NormalizePlcProjectName(node));
}
