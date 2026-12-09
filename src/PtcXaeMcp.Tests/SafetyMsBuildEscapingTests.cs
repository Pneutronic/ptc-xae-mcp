using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Issue #126: the XAE writes .splcproj Include paths with MSBuild escaping ('(' = %28). The safety tools read the
/// real path, compare real paths and write escaped ones.
/// </summary>
public sealed class SafetyMsBuildEscapingTests : IDisposable
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Safety", "TemplateProject");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-safety-esc-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _splcproj;

    private const string EscapedInclude = @"TwinSafeGroup1\Alias Devices\Hardware\Box 1 %28EL1918%29.sds";
    private const string RealInclude = @"TwinSafeGroup1\Alias Devices\Hardware\Box 1 (EL1918).sds";

    public SafetyMsBuildEscapingTests()
    {
        foreach (string f in Directory.EnumerateFiles(FixtureDir, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(_dir, Path.GetRelativePath(FixtureDir, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        _splcproj = Path.Combine(_dir, "TemplateProject.splcproj");

        // A hardware alias device whose file name has parentheses, registered the way the XAE writes it.
        string real = Path.Combine(_dir, RealInclude);
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        File.WriteAllText(real, File.ReadAllText(Path.Combine(_dir, "TwinSafeGroup1", "Alias Devices", "Run.sds"))
            .Replace("<SDSID>2</SDSID>", "<SDSID>7</SDSID>", StringComparison.Ordinal)
            .Replace("<Type>1</Type>", "<Type>3</Type>", StringComparison.Ordinal));
        File.WriteAllText(_splcproj, File.ReadAllText(_splcproj).Replace(
            "<None Include=\"TwinSafeGroup1\\Alias Devices\\Run.sds\" />",
            "<None Include=\"TwinSafeGroup1\\Alias Devices\\Run.sds\" />\n    <None Include=\"" + EscapedInclude + "\" />",
            StringComparison.Ordinal));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("Box 1 %28EL1918%29.sds", "Box 1 (EL1918).sds")]
    [InlineData("a%3Bb%27c%40d%24e", "a;b'c@d$e")]
    [InlineData("100%", "100%")]           // a lone '%' stays
    [InlineData("50%zz", "50%zz")]         // not hex
    [InlineData("%2", "%2")]               // too short
    [InlineData("plain.sds", "plain.sds")]
    public void Unescape_DecodesValidHexPairsOnly(string raw, string expected) =>
        Assert.Equal(expected, MsBuildEscaping.Unescape(raw));

    [Theory]
    [InlineData("Box 1 (EL1918).sds", "Box 1 %28EL1918%29.sds")]
    [InlineData("50%", "50%25")]
    [InlineData("bSI_Plain", "bSI_Plain")]
    public void Escape_EscapesTheMsBuildSpecialCharacters(string real, string expected)
    {
        Assert.Equal(expected, MsBuildEscaping.Escape(real));
        Assert.Equal(real, MsBuildEscaping.Unescape(MsBuildEscaping.Escape(real)));
    }

    [Fact]
    public void Parser_ReturnsTheRealPath()
    {
        var proj = SafetySplcprojParser.Parse(File.ReadAllText(_splcproj));
        Assert.Contains(proj.AliasDevices, a => a.IncludePath == RealInclude && a.Kind == AliasDeviceKind.Hardware);
        Assert.DoesNotContain(proj.AliasDevices, a => a.IncludePath.Contains("%28", StringComparison.Ordinal));
    }

    [Fact]
    public void Snapshot_ReadsTheEscapedDevice_InsteadOfReportingItMissing()
    {
        var snap = SafetyProjectSnapshot.Load(_splcproj);
        var device = Assert.Single(snap.AliasDevices, a => a.IncludePath == RealInclude);
        Assert.NotNull(device.Info);
        Assert.Equal(7, device.Info!.SdsId);
    }

    [Fact]
    public void Add_InAProjectWithAnEscapedInclude_LeavesThatIncludeAsItWas_AndSkipsItsSdsId()
    {
        var r = SafetyAliasDeviceWriter.Add(_splcproj, "bSI_Probe", 2, null);

        Assert.Equal(8, r.SdsId);   // 7 is taken by the escaped hardware device
        string xml = File.ReadAllText(_splcproj);
        Assert.Contains(EscapedInclude, xml, StringComparison.Ordinal);
        Assert.DoesNotContain(RealInclude, xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Editor_AddingTheRealPathOfAnEscapedInclude_IsIdempotent()
    {
        string xml = File.ReadAllText(_splcproj);
        var (updated, changed) = SafetySplcprojEditor.AddAliasDevice(xml, RealInclude, newNextSdsId: null);
        Assert.False(changed);
        Assert.Equal(xml, updated);
    }

    [Fact]
    public void Editor_WritesAnEscapedInclude()
    {
        string xml = File.ReadAllText(_splcproj);
        var (updated, changed) = SafetySplcprojEditor.AddAliasDevice(xml, @"TwinSafeGroup1\Alias Devices\Hardware\Box 2 (EL1918).sds", null);
        Assert.True(changed);
        Assert.Contains(@"Box 2 %28EL1918%29.sds", updated, StringComparison.Ordinal);
    }

    [Fact]
    public void Rename_StandardDevice_InAProjectWithAnEscapedHardwareDevice_Plans()
    {
        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_Run");
        Assert.Equal(2, plan.SdsId);
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Box 1 (EL1918)", "bSI_Box"));
        Assert.Contains("not a standard alias device", ex.Message);
    }
}
