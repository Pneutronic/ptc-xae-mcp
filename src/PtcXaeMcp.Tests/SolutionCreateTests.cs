using FluentAssertions;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;
using Xunit;

namespace PtcXaeMcp.Tests;

/// <summary>Issue #81: twincat_solution_create makes a new solution with one empty TwinCAT project.</summary>
public sealed class SolutionCreateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ptc-sln-create-").FullName;
    private readonly string _template;

    public SolutionCreateTests()
    {
        _template = Path.Combine(_dir, "tpl", "TwinCAT Project.tsproj");
        Directory.CreateDirectory(Path.GetDirectoryName(_template)!);
        File.WriteAllText(_template, "<TcSmProject><Project/></TcSmProject>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private Task<string> Create(FakeTwinCatSession fake, string dest, string name = "NewSolution", bool closeCurrentFirst = false,
        IReadOnlyList<string>? candidates = null, bool shell64 = false, params string[] runningHosts) =>
        new LifecycleCoordinator(fake)
        {
            ExeExists = exe => shell64 || !exe.StartsWith(@"C:\Program Files\", StringComparison.OrdinalIgnoreCase),
            ShellHasTwinCat = _ => true,
            RunningHosts = () => runningHosts,
        }.CreateSolutionAsync(dest, name, closeCurrentFirst, CancellationToken.None,
            templateCandidates: candidates ?? [Path.Combine(_dir, "missing.tsproj"), _template]);

    [Fact]
    public async Task Create_NoSolutionOpen_CreatesFromTheFirstExistingTemplateAndProvesIt()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        string dest = Path.Combine(_dir, "out");

        string result = await Create(fake, dest);

        string sln = Path.Combine(dest, "NewSolution.sln");
        result.Should().StartWith($"Created solution {sln}")
            .And.Contain(Path.Combine(dest, "NewSolution", "NewSolution.tsproj"))
            .And.Contain($"(template {_template})")
            .And.Contain($"the open solution is {sln}")
            .And.Contain("twincat_plc_project_create");
        fake.CallLog.Should().Contain($"CreateSolution({dest},NewSolution,{_template})");
        fake.CallLog.Should().Contain("SaveAll()");
        fake.CallLog.Should().NotContain(c => c.StartsWith("ConnectOrLaunch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_NoXae_LaunchesOneWithoutASolution()
    {
        var fake = new FakeTwinCatSession { IsConnected = false, ConnectCallback = () => true };

        string result = await Create(fake, Path.Combine(_dir, "out"));

        result.Should().StartWith("Created solution");
        fake.CallLog.Should().Contain("ConnectOrLaunch(launchWith=<null>)");
    }

    // The plain launch started the 32-bit XAE next to an installed 64-bit one; the new project then selects the 64-bit one.
    [Fact]
    public async Task Create_NoXae_StartsThe64BitXaeWhenInstalled()
    {
        var fake = new FakeTwinCatSession { IsConnected = false, ConnectCallback = () => true };

        await Create(fake, Path.Combine(_dir, "out"), shell64: true);

        fake.CallLog.Should().Contain("ConnectOrLaunch(launchWith=<null>, host=Shell64)");
    }

    [Fact]
    public async Task Create_AnXaeAlreadyRuns_DoesNotForceAHost()
    {
        var fake = new FakeTwinCatSession { IsConnected = false, ConnectCallback = () => true };

        await Create(fake, Path.Combine(_dir, "out"), shell64: true, runningHosts: "TcXaeShell.DTE.15.0");

        fake.CallLog.Should().Contain("ConnectOrLaunch(launchWith=<null>)");
    }

    [Fact]
    public async Task Create_XaeDoesNotStart_IsAnError()
    {
        var fake = new FakeTwinCatSession { IsConnected = false, ConnectCallback = () => false };

        (await Create(fake, Path.Combine(_dir, "out"))).Should().StartWith("[Error] Unable to connect");
        fake.CallLog.Should().NotContain(c => c.StartsWith("CreateSolution", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_SolutionOpen_NeedsCloseCurrentFirst()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        string dest = Path.Combine(_dir, "out");

        (await Create(fake, dest)).Should().StartWith("[Error] A solution is already open");
        fake.CallLog.Should().NotContain(c => c.StartsWith("CreateSolution", StringComparison.Ordinal));

        (await Create(fake, dest, closeCurrentFirst: true)).Should().StartWith("Created solution");
        fake.CallLog.Should().Contain("CloseSolution(saveFirst=False)");
    }

    [Fact]
    public async Task Create_NoTemplateInstalled_NamesTheSearchedPaths()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        string a = Path.Combine(_dir, "a.tsproj"), b = Path.Combine(_dir, "b.tsproj");

        string result = await Create(fake, Path.Combine(_dir, "out"), candidates: [a, b]);

        result.Should().StartWith("[Error] The TwinCAT project template was not found").And.Contain(a).And.Contain(b);
        fake.CallLog.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("My.Solution")]
    [InlineData(" Padded")]
    public async Task Create_BadName_IsRefusedBeforeTheXae(string name)
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        (await Create(fake, Path.Combine(_dir, "out"), name)).Should().StartWith("[Error] name");
        fake.CallLog.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_NonEmptyOrRelativeDestDir_IsRefused()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        string busy = Path.Combine(_dir, "busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy, "x.txt"), "x");

        (await Create(fake, busy)).Should().StartWith("[Error] destDir").And.Contain("not empty");
        (await Create(fake, "relative\\dir")).Should().StartWith("[Error] destDir must be an absolute path");
        (await Create(fake, Path.Combine(_dir, "no-parent", "out"))).Should().StartWith("[Error] The parent directory of destDir does not exist");
        fake.CallLog.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_XaeReturnsButNoFilesLanded_IsAnError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        fake.NoOpMutations.Add(nameof(FakeTwinCatSession.CreateSolution));

        (await Create(fake, Path.Combine(_dir, "out"))).Should().StartWith("[Error] The new solution did not land");
    }

    // 4024 test 2026-12-04: a new destDir made AddFromTemplate fail (DirectoryNotFoundException); the 4024 XAE does not
    // create it. The tool creates it before the XAE is called.
    [Fact]
    public async Task Create_NewDestDir_IsCreatedBeforeTheXaeIsCalled()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        string dest = Path.Combine(_dir, "brand-new");
        Directory.Exists(dest).Should().BeFalse();

        (await Create(fake, dest)).Should().StartWith("Created solution");
        File.Exists(Path.Combine(dest, "NewSolution.sln")).Should().BeTrue();
    }

    // 4024 test 2026-12-04: after a failed create an unnamed solution stayed open (get_active_project took 20 s, a build
    // opened "Save As"). The tool closes it without saving and removes the directory it made.
    [Fact]
    public async Task Create_XaeFails_ClosesTheHalfCreatedSolution_AndRemovesItsOwnDestDir()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, CreateSolutionThrows = new InvalidOperationException("AddFromTemplate failed: boom") };
        string dest = Path.Combine(_dir, "fails");

        string result = await Create(fake, dest);

        result.Should().Be($"[Error] The solution could not be created: AddFromTemplate failed: boom. " +
                           $"The half-created solution was closed without saving; '{dest}' was removed again.");
        fake.CallLog.Should().Contain("CloseSolution(saveFirst=False)");
        fake.CallLog.Should().NotContain("SaveAll()");
        Directory.Exists(dest).Should().BeFalse();

        fake.CreateSolutionThrows = null;
        (await Create(fake, dest)).Should().StartWith("Created solution", "the same call can simply be repeated");
    }

    [Fact]
    public async Task Create_XaeFails_InAnEmptyDirOfTheCaller_EmptiesItButKeepsIt()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, CreateSolutionThrows = new InvalidOperationException("boom") };
        string dest = Path.Combine(_dir, "callers");
        Directory.CreateDirectory(dest);

        (await Create(fake, dest)).Should().EndWith($"'{dest}' was emptied again.");
        Directory.Exists(dest).Should().BeTrue();
        Directory.EnumerateFileSystemEntries(dest).Should().BeEmpty();
    }

    [Fact]
    public async Task Create_BadHost_IsRefused()
    {
        var fake = new FakeTwinCatSession { IsConnected = true };
        (await new LifecycleCoordinator(fake).CreateSolutionAsync(Path.Combine(_dir, "out"), "S", false, CancellationToken.None, host: "128",
            templateCandidates: [_template])).Should().StartWith("[Error] host must be auto, 64 or 32");
    }

    [Fact]
    public void Candidates_InstallDirFirst_Then4026And4024Defaults_WithoutDuplicates()
    {
        var list = TwinCatProjectTemplate.Candidates(@"C:\Program Files (x86)\Beckhoff\TwinCAT\3.1\", @"C:\Program Files (x86)", @"C:\");

        list.Should().Equal(
            @"C:\Program Files (x86)\Beckhoff\TwinCAT\3.1\Components\Base\PrjTemplate\TwinCAT Project.tsproj",
            @"C:\TwinCAT\3.1\Components\Base\PrjTemplate\TwinCAT Project.tsproj");
    }

    [Fact]
    public void Candidates_NoInstallDir_StillTriesBothDefaults()
    {
        TwinCatProjectTemplate.Candidates(null, @"C:\Program Files (x86)", @"D:\").Should().Equal(
            @"C:\Program Files (x86)\Beckhoff\TwinCAT\3.1\Components\Base\PrjTemplate\TwinCAT Project.tsproj",
            @"D:\TwinCAT\3.1\Components\Base\PrjTemplate\TwinCAT Project.tsproj");
    }
}
