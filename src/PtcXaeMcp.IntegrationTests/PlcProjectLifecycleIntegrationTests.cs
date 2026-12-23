using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PtcXaeMcp.IntegrationTests;

/// <summary>
/// plc-project-lifecycle end to end. Never mutates the fixture copy
/// the other tests use: the fixture is archived (.tszip) and unpacked as a scratch solution in %TEMP%,
/// every PLC-project operation runs there, and the fixture is reopened at the end.
/// Flow: save_archive → open_archive → plc_project_create (Standard) → build_plc green → export .tpzip →
/// import under a new name (same POU files) → instance_from_tmc refusal (module name taken) → reopen fixture.
/// </summary>
[Collection("Stage XAE")]
[Trait("Stage", "XAE")]
public sealed class PlcProjectLifecycleIntegrationTests : IAsyncLifetime
{
    private McpClient? _client;
    private bool _ready;
    private string _fixtureSln = string.Empty;
    private readonly string _work = Path.Combine(Path.GetTempPath(), "ptc-xae-mcp-lifecycle-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        var fixture = LiveXae.FixtureSln();
        if (fixture is not null)
        {
            _fixtureSln = fixture;
            try
            {
                var transport = new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = new Uri("http://localhost:5010/"),
                    ConnectionTimeout = TimeSpan.FromSeconds(5),
                });
                _client = await McpClient.CreateAsync(transport,
                    cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
                // Start from the fixture (an earlier class may have closed it), like OpenProjectIntegrationTests.
                await _client.CallToolAsync("twincat_open_project",
                    new Dictionary<string, object?> { ["slnPath"] = _fixtureSln, ["closeCurrentFirst"] = true });
                _ready = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _ready = false;
            }
        }
        LiveXae.Announce(_ready, _fixtureSln);
    }

    public async Task DisposeAsync()
    {
        if (_client is not null)
        {
            // Always hand the fixture back to the following tests.
            try
            {
                await _client.CallToolAsync("twincat_open_project",
                    new Dictionary<string, object?> { ["slnPath"] = _fixtureSln, ["closeCurrentFirst"] = true });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[lifecycle] reopening the fixture failed: {ex.Message}");
            }
            await _client.DisposeAsync();
        }
        try { if (Directory.Exists(_work)) Directory.Delete(_work, recursive: true); }
        catch (IOException) { /* the XAE may still hold a file; %TEMP% is cleaned later */ }
        catch (UnauthorizedAccessException) { }
    }

    [Trait("Description", "Fixture als .tszip archivieren, als Scratch-Solution öffnen, PLC-Projekt anlegen, bauen, als .tpzip exportieren und unter neuem Namen importieren; danach Fixture wieder öffnen.")]
    [SkippableFact(Timeout = 900_000)]
    public async Task Lifecycle_ArchiveOpenCreateBuildExportImport()
    {
        LiveXae.GuardReady(_ready);
        Directory.CreateDirectory(_work);

        // 1. Archive the open fixture.
        string tszip = Path.Combine(_work, "Fixture.tszip");
        string text = await Call("twincat_solution_save_archive", new() { ["tszipPath"] = tszip });
        Assert.StartsWith("Saved the solution as archive", text);
        Assert.True(new FileInfo(tszip).Length > 0);

        // 2. Unpack it as a scratch solution and open it.
        string dest = Path.Combine(_work, "Scratch");
        text = await Call("twincat_solution_open_archive",
            new() { ["tszipPath"] = tszip, ["destDir"] = dest, ["name"] = "LcScratch", ["closeCurrentFirst"] = true });
        Assert.StartsWith("Opened archive", text);
        string active = await Call("twincat_get_active_project", new());
        Assert.Contains("LcScratch", active);

        // 3. New PLC project from the Beckhoff standard template; a bad template is refused, not a dialog.
        text = await Call("twincat_plc_project_create", new() { ["name"] = "LcStd", ["template"] = "No Such Template" }, expectError: true);
        Assert.Contains("not found", text);
        text = await Call("twincat_plc_project_create", new() { ["name"] = "LcStd" });
        Assert.StartsWith("Created PLC project 'LcStd'", text);
        text = await Call("twincat_plc_project_create", new() { ["name"] = "LcStd" }, expectError: true);
        Assert.Contains("already exists", text);

        // 4. It builds.
        text = await Call("twincat_build_plc", new() { ["plcProjectName"] = "LcStd" });
        Assert.Contains("Build succeeded", text, StringComparison.OrdinalIgnoreCase);

        // 4b. Search and list cover both PLC projects; a prefix selects one, an unknown one is refused (#164).
        string stdRoot = Regex.Match(await Call("twincat_plc_list", new() { ["kind"] = "POU" }), @"TIPC\^LcStd\^[^\^\r\n]+").Value;
        Assert.NotEmpty(stdRoot);
        text = await Call("twincat_plc_search", new() { ["pattern"] = "PROGRAM MAIN", ["scope"] = "declaration" });
        Assert.Contains(FixtureLayout.PlcName + "^", text);
        Assert.Contains(stdRoot + "^POUs^MAIN", text);
        text = await Call("twincat_plc_search", new() { ["pattern"] = "PROGRAM MAIN", ["pathPrefix"] = stdRoot + "^POUs" });
        Assert.StartsWith("Found 1 match", text);
        Assert.Contains("in PLC project LcStd", text);
        text = await Call("twincat_plc_search", new() { ["pattern"] = "x", ["pathPrefix"] = "TIPC^Nope^DUTs" }, expectError: true);
        Assert.Contains(stdRoot, text);

        // 4c. PLCopen from one PLC project into the other: new objects land in their folders, Replace replaces them there,
        // Rename makes a copy, and the first PLC project stays as it is (#163).
        string xml = Path.Combine(_work, "objects.xml");
        string fb = stdRoot + "^POUs^FB_StepChain", dut = stdRoot + "^DUTs^ST_FixtureRecord";
        await Call("twincat_plcopen_export", new()
        {
            ["filePath"] = xml, ["selector"] = "POUs.FB_StepChain;DUTs.ST_FixtureRecord", ["plcProjectName"] = FixtureLayout.PlcName,
        });
        text = await Call("twincat_plcopen_import", new() { ["filePath"] = xml, ["plcProjectName"] = "LcStd" });
        Assert.Contains("added 2", text);
        string original = await ReadText(fb, "POU");
        await ReadText(dut, "DUT");

        await Call("twincat_plc_replace_text", new()
        {
            ["path"] = fb, ["kind"] = "POU", ["section"] = "declaration", ["oldText"] = "FUNCTION_BLOCK FB_StepChain",
            ["newText"] = "// changed here\r\nFUNCTION_BLOCK FB_StepChain",
        });
        Assert.Contains("changed here", await ReadText(fb, "POU"));
        text = await Call("twincat_plcopen_import", new() { ["filePath"] = xml, ["conflictMode"] = "None", ["plcProjectName"] = "LcStd" }, expectError: true);
        Assert.Contains("already exist", text);
        text = await Call("twincat_plcopen_import", new() { ["filePath"] = xml, ["conflictMode"] = "Skip", ["plcProjectName"] = "LcStd" });
        Assert.Contains("skipped 2", text);
        Assert.Contains("changed here", await ReadText(fb, "POU"));
        text = await Call("twincat_plcopen_import", new() { ["filePath"] = xml, ["conflictMode"] = "Replace", ["plcProjectName"] = "LcStd" });
        Assert.Contains("replaced 2", text);
        Assert.DoesNotContain("moved", text);
        Assert.Equal(original, await ReadText(fb, "POU"));
        text = await Call("twincat_plc_list", new() { ["parentPath"] = stdRoot });
        Assert.DoesNotContain("FB_StepChain_1", text);
        Assert.DoesNotContain("ST_FixtureRecord_1", text);

        text = await Call("twincat_plcopen_import", new() { ["filePath"] = xml, ["conflictMode"] = "Rename", ["plcProjectName"] = "LcStd" });
        Assert.Contains("renamed 2", text);
        Assert.Equal(original, await ReadText(fb, "POU"));
        await Call("twincat_plc_delete", new() { ["path"] = fb + "_1", ["kind"] = "POU" });
        await Call("twincat_plc_delete", new() { ["path"] = dut + "_1", ["kind"] = "DUT" });

        // 5. Export → import under a new name: same POU files.
        string tpzip = Path.Combine(_work, "LcStd.tpzip");
        text = await Call("twincat_plc_project_export", new() { ["plcProjectName"] = "LcStd", ["tpzipPath"] = tpzip });
        Assert.StartsWith("Exported PLC project 'LcStd'", text);
        text = await Call("twincat_plc_project_import", new() { ["tpzipPath"] = tpzip, ["name"] = "LcImp" });
        Assert.StartsWith("Imported", text);
        Assert.Contains("LcImp", text);
        Assert.Equal(PouFiles(Path.Combine(dest, "LcStd")), PouFiles(Path.Combine(dest, "LcImp")));

        // 6. AMS port: read, set (saved in the .tsproj), refused when another PLC or a task has it (#159).
        string tsproj = Directory.GetFiles(dest, "*.tsproj", SearchOption.AllDirectories).Single();
        text = await Call("twincat_plc_ams_port", new() { ["plcProjectName"] = "LcImp", ["amsPort"] = 860 });
        Assert.Contains("AMS port 860 (was", text);
        Assert.Contains("read-back: 860; saved", text);
        Assert.Contains("AmsPort=\"860\"", File.ReadAllText(tsproj));
        text = await Call("twincat_plc_ams_port", new() { ["plcProjectName"] = "LcStd", ["amsPort"] = 860 }, expectError: true);
        Assert.Contains("already used by PLC project 'LcImp'", text);
        text = await Call("twincat_plc_ams_port", new() { ["plcProjectName"] = "LcStd", ["amsPort"] = 350 }, expectError: true);
        Assert.Contains("already used by task", text);

        // 7. Remove a PLC project: gone from the solution, its files stay; it can be added again in place (#160).
        string impDir = Path.Combine(dest, "LcImp");
        string[] pousBefore = PouFiles(impDir);
        text = await Call("twincat_plc_project_remove", new() { ["plcProjectName"] = "LcImp" });
        Assert.StartsWith("Removed PLC project 'LcImp'", text);
        Assert.DoesNotContain("[Warn]", text);
        Assert.DoesNotContain("LcImp", File.ReadAllText(tsproj));
        Assert.Equal(pousBefore, PouFiles(impDir));
        text = await Call("twincat_plc_project_remove", new() { ["plcProjectName"] = "LcImp" }, expectError: true);
        Assert.Contains("No PLC project 'LcImp'", text);
        text = await Call("twincat_plc_project_add_existing", new()
        {
            ["path"] = Directory.GetFiles(impDir, "*.plcproj").Single(), ["mode"] = "IN_PLACE",
        });
        Assert.Contains("assigned by the XAE", text);

        // 8. A .tmc whose module name is already a TIPC child is refused before the XAE (live: it would duplicate it).
        string tmc = Directory.GetFiles(dest, "*.tmc", SearchOption.AllDirectories)
            .First(f => Path.GetFileName(Path.GetDirectoryName(f)!) == FixtureLayout.PlcName);
        text = await Call("twincat_plc_instance_from_tmc", new() { ["tmcPath"] = tmc }, expectError: true);
        Assert.Contains("already exists", text);
    }

    private static string[] PouFiles(string projectDir) =>
        Directory.GetFiles(projectDir, "*.TcPOU", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(projectDir, f))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private Task<string> ReadText(string path, string kind) => Call("twincat_plc_read", new() { ["path"] = path, ["kind"] = kind });

    private async Task<string> Call(string tool, Dictionary<string, object?> args, bool expectError = false)
    {
        var result = await _client!.CallToolAsync(tool, args);
        string text = string.Join("\n", (result.Content ?? []).OfType<TextContentBlock>().Select(c => c.Text));
        Console.WriteLine($"[lifecycle] {tool}: {text}");
        if (expectError)
            Assert.StartsWith("[Error]", text);
        else
            Assert.False(text.StartsWith("[Error]", StringComparison.Ordinal), $"{tool} failed: {text}");
        return text;
    }
}
