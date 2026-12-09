using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// The disk side of twincat_safety_rename_alias_device: every check before the XAE renames the item, and the
/// read-back after. The rename itself is the XAE's (ProjectItem.Name); these tests play its part by moving the file
/// and rewriting the .splcproj entry and checksum the way the TwinSAFE editor does.
/// </summary>
public sealed class SafetyAliasDeviceRenamerTests : IDisposable
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Safety", "TemplateProject");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-safety-rename-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _splcproj;

    public SafetyAliasDeviceRenamerTests()
    {
        foreach (string f in Directory.EnumerateFiles(FixtureDir, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(_dir, Path.GetRelativePath(FixtureDir, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        _splcproj = Path.Combine(_dir, "TemplateProject.splcproj");
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string AliasDir => Path.Combine(_dir, "TwinSafeGroup1", "Alias Devices");

    private string Snapshot() => string.Join("|", Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)
        .OrderBy(f => f, StringComparer.Ordinal).Select(f => Path.GetRelativePath(_dir, f) + ":" + File.ReadAllText(f)));

    // What the TwinSAFE editor does on rename: move the file, point the entry at it, write a new project checksum.
    private void RenameLikeTheXae(string oldName, string newName, string crc)
    {
        File.Move(Path.Combine(AliasDir, oldName + ".sds"), Path.Combine(AliasDir, newName + ".sds"));
        string xml = File.ReadAllText(_splcproj)
            .Replace($@"Alias Devices\{oldName}.sds", $@"Alias Devices\{newName}.sds", StringComparison.Ordinal)
            .Replace("<Project DefaultTargets", $"<Project Crc=\"{crc}\" DefaultTargets", StringComparison.Ordinal);
        File.WriteAllText(_splcproj, xml);
    }

    [Fact]
    public void Plan_FindsTheDevice_KeepsTheFolder_AndListsTheBoundSafetyVariable_WithoutWriting()
    {
        string before = Snapshot();

        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_Run");

        Assert.Equal(@"TwinSafeGroup1\Alias Devices\Run.sds", plan.OldRelativePath);
        Assert.Equal(@"TwinSafeGroup1\Alias Devices\bSQ_Run.sds", plan.NewRelativePath);
        Assert.Equal(Path.Combine(AliasDir, "bSQ_Run.sds"), plan.NewFullPath);
        Assert.Equal(2, plan.SdsId);
        Assert.Equal(1, plan.SubType);
        Assert.Contains("TwinSafeGroup1: GroupPort_RunStop", plan.SafetyVariables);
        Assert.Null(plan.ProjectCrc);   // the template carries no project checksum
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Plan_DefaultNameWithSpaces_IsFound()
    {
        RenameLikeTheXae("Run", "Standard In Var 1", "1");
        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "Standard In Var 1", "bSQ_Start");
        Assert.Equal(@"TwinSafeGroup1\Alias Devices\Standard In Var 1.sds", plan.OldRelativePath);
        Assert.Equal("1", plan.ProjectCrc);
    }

    [Fact]
    public void Plan_MatchesCaseInsensitively_WhenThereIsNoExactMatch()
    {
        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "run", "bSQ_Run");
        Assert.Equal("Run", plan.OldName);
    }

    [Fact]
    public void Plan_UnknownDevice_ListsTheStandardDevices()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Nope", "bSQ_Run"));
        Assert.Contains("not found", ex.Message);
        Assert.Contains("ErrorAcknowledgement", ex.Message);
        Assert.Contains("Run", ex.Message);
    }

    [Fact]
    public void Plan_NewNameTakenByAnotherDevice_IsRefused_CaseInsensitive()
    {
        SafetyAliasDeviceWriter.Add(_splcproj, "bSQ_Taken", 1, null);
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_TAKEN"));
        Assert.Contains("already exists", ex.Message);
    }

    [Fact]
    public void Plan_UnregisteredFileWithTheNewName_IsRefused()
    {
        File.WriteAllText(Path.Combine(AliasDir, "bSQ_Stray.sds"), "keep me");
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_Stray"));
        Assert.Contains("not registered", ex.Message);
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(AliasDir, "bSQ_Stray.sds")));
    }

    [Fact]
    public void Plan_HardwareAliasDevice_IsRefused()
    {
        string run = Path.Combine(AliasDir, "Run.sds");
        File.WriteAllText(run, File.ReadAllText(run).Replace("<Type>1</Type>", "<Type>3</Type>", StringComparison.Ordinal));
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_Run"));
        Assert.Contains("not a standard alias device", ex.Message);
    }

    [Theory]
    [InlineData("bSQ Run")]
    [InlineData(@"..\bSQ_Run")]
    [InlineData("xRun")]
    [InlineData("")]
    public void Plan_InvalidNewName_IsRefused(string newName) =>
        Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", newName));

    [Fact]
    public void ReadBack_AfterTheXaeRenamed_ReportsTheNewEntryAndTheUpdatedChecksum()
    {
        RenameLikeTheXae("Run", "Standard In Var 1", "2144518479");
        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "Standard In Var 1", "bSQ_Start");

        File.Move(plan.OldFullPath, plan.NewFullPath);
        File.WriteAllText(_splcproj, File.ReadAllText(_splcproj)
            .Replace(@"Alias Devices\Standard In Var 1.sds", @"Alias Devices\bSQ_Start.sds", StringComparison.Ordinal)
            .Replace("Crc=\"2144518479\"", "Crc=\"3621782449\"", StringComparison.Ordinal));

        var result = SafetyAliasDeviceRenamer.ReadBack(plan);

        Assert.Equal(2, result.SdsIdReadBack);
        Assert.Equal("3621782449", result.ProjectCrcAfter);
        string text = SafetyAliasDeviceRenamer.Describe(result);
        Assert.Contains("'Standard In Var 1' renamed to 'bSQ_Start'", text);
        Assert.Contains("2144518479 -> 3621782449", text);
        Assert.Contains("GroupPort_RunStop", text);
    }

    [Fact]
    public void ReadBack_WhenNothingChangedOnDisk_Throws()
    {
        var plan = SafetyAliasDeviceRenamer.Plan(_splcproj, "Run", "bSQ_Run");
        var ex = Assert.Throws<InvalidOperationException>(() => SafetyAliasDeviceRenamer.ReadBack(plan));
        Assert.Contains("do not show it", ex.Message);
    }
}
