using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PtcXaeMcp.IntegrationTests;

/// <summary>
/// Live round trip of twincat_variant_create / twincat_variant_set_item / twincat_variant_delete on the
/// neutral fixture: create Machine and Simulation, disable a box in Simulation only, read the value back per
/// variant, delete Simulation. The run works on a per-run copy of the fixture; the last variant (Machine, the
/// active one) cannot be deleted, so it stays in that copy.
/// </summary>
[Collection("Stage XAE")]
[Trait("Stage", "XAE")]
public class VariantEditingIntegrationTests : IAsyncLifetime
{
    private const string ServerUrl = "http://localhost:5010/";
    private McpClient? _client;
    private bool _ready;
    private string _fixtureSln = string.Empty;

    public async Task InitializeAsync()
    {
        var fixture = LiveXae.FixtureSln();
        if (fixture is null) { LiveXae.Announce(false, string.Empty); return; }
        _fixtureSln = fixture;
        try
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(ServerUrl),
                ConnectionTimeout = TimeSpan.FromSeconds(5)
            });
            _client = await McpClient.CreateAsync(transport,
                cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
            _ready = true;
        }
        catch { _ready = false; }
        LiveXae.Announce(_ready, _fixtureSln);
    }

    public async Task DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
    }

    private async Task<string> CallAsync(string tool, Dictionary<string, object?> args)
    {
        var result = await _client!.CallToolAsync(tool, args,
            cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token);
        return string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));
    }

    private async Task<JsonElement> StatusAsync()
    {
        string json = await CallAsync("twincat_get_variant_status", []);
        Assert.False(json.StartsWith("[Error]", StringComparison.Ordinal), json);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static List<string> Variants(JsonElement status) =>
        status.GetProperty("availableVariants").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();

    [SkippableFact]
    public async Task CreateSetItemDelete_RoundTrip()
    {
        LiveXae.GuardReady(_ready);

        // Own variant names, so the test does not depend on what another test of the class left in the per-run copy
        // (the axis test below creates its own variants and keeps them).
        const string machine = "McpMachine";
        const string sim = "McpSimulation";
        var before = Variants(await StatusAsync());
        Skip.If(before.Contains(machine) || before.Contains(sim), "the fixture copy still holds this test's variants");

        string r1 = await CallAsync("twincat_variant_create", new() { ["variantName"] = machine });
        Assert.DoesNotContain("[Error]", r1, StringComparison.Ordinal);
        string r2 = await CallAsync("twincat_variant_create", new() { ["variantName"] = sim });
        Assert.DoesNotContain("[Error]", r2, StringComparison.Ordinal);

        var created = await StatusAsync();
        Assert.Equal(before.Concat([machine, sim]).Order().ToArray(), Variants(created).Order().ToArray());
        string original = created.GetProperty("activeVariant").GetString() ?? string.Empty;

        string duplicate = await CallAsync("twincat_variant_create", new() { ["variantName"] = machine.ToLowerInvariant() });
        Assert.StartsWith("[Error]", duplicate, StringComparison.Ordinal);

        string set = await CallAsync("twincat_variant_set_item", new()
        {
            ["treePath"] = FixtureLayout.El1008Path,
            ["variant"] = sim,
            ["disabled"] = true,
        });
        Assert.DoesNotContain("[Error]", set, StringComparison.Ordinal);
        var rows = JsonDocument.Parse(set).RootElement.GetProperty("variants").EnumerateArray()
            .ToDictionary(r => r.GetProperty("variant").GetString()!, r => r.GetProperty("disabled").GetBoolean());
        Assert.True(rows[sim]);
        Assert.False(rows[machine]);

        // The original variant is active again after the call.
        Assert.Equal(original, (await StatusAsync()).GetProperty("activeVariant").GetString());

        // The active variant cannot be deleted. In a project without variants that is the first one created here and it
        // stays; otherwise the variant that was active before stays and both of ours go.
        string[] ours = [machine, sim];
        var toDelete = ours.Where(v => v != original).ToArray();
        if (ours.Contains(original))
        {
            string refused = await CallAsync("twincat_variant_delete", new() { ["variantName"] = original });
            Assert.StartsWith("[Error]", refused, StringComparison.Ordinal);
        }
        foreach (string v in toDelete)
        {
            string deleted = await CallAsync("twincat_variant_delete", new() { ["variantName"] = v });
            Assert.DoesNotContain("[Error]", deleted, StringComparison.Ordinal);
        }
        var expected = ours.Contains(original) ? before.Concat([original]) : before;
        Assert.Equal(expected.Order().ToArray(), Variants(await StatusAsync()).Order().ToArray());
    }

    private static Dictionary<string, JsonElement> Rows(string setItemJson) =>
        JsonDocument.Parse(setItemJson).RootElement.GetProperty("variants").EnumerateArray()
            .ToDictionary(r => r.GetProperty("variant").GetString()!, r => r.Clone());

    private async Task<Dictionary<string, JsonElement>> SetSimulationAsync(string treePath, string variant, bool on)
    {
        string result = await CallAsync("twincat_variant_set_item", new()
        {
            ["treePath"] = treePath,
            ["variant"] = variant,
            ["simulation"] = on,
        });
        Assert.DoesNotContain("[Error]", result, StringComparison.Ordinal);
        return Rows(result);
    }

    /// <summary>
    /// Issue #50: the Simulation Mode of a real (CoE) NC axis and of the EtherCAT master is on in one variant and off
    /// in the other. Own variant and axis names, so it does not depend on the other test of the class.
    /// </summary>
    [SkippableFact]
    public async Task SimulationMode_PerVariant_AxisAndEtherCatMaster()
    {
        LiveXae.GuardReady(_ready);

        const string machine = "AxMachine";
        const string sim = "AxSimulation";
        const string axisName = "McpVariantAxis";
        var variants = Variants(await StatusAsync());
        Skip.If(variants.Contains(machine) || variants.Contains(sim), "the fixture copy still holds this test's variants");

        string list = await CallAsync("twincat_list_nc_tasks_axes", []);
        var task = System.Text.RegularExpressions.Regex.Match(list, @"TINC\^[^\r\n,""]*?SAF").Value;
        Skip.If(task.Length == 0, "the fixture has no NC task");
        Skip.If(list.Contains(axisName, StringComparison.Ordinal), "the fixture copy still holds this test's axis");

        // The XAE offers the Simulation Mode only on an axis with a real drive, so give the new axis one.
        string axisCreated = await CallAsync("twincat_create_axis", new() { ["ncTaskPath"] = task, ["axisName"] = axisName });
        Assert.DoesNotContain("[Error]", axisCreated, StringComparison.Ordinal);
        string axis = task + "^Axes^" + axisName;

        foreach (string v in new[] { machine, sim })
        {
            string created = await CallAsync("twincat_variant_create", new() { ["variantName"] = v });
            Assert.DoesNotContain("[Error]", created, StringComparison.Ordinal);
        }

        // A fresh axis has the simulation encoder: no Simulation Mode, refused before any change.
        string refused = await CallAsync("twincat_variant_set_item", new()
        {
            ["treePath"] = axis, ["variant"] = sim, ["simulation"] = true,
        });
        Assert.StartsWith("[Error]", refused, StringComparison.Ordinal);
        Assert.Contains("simulation encoder", refused, StringComparison.Ordinal);

        string configured = await CallAsync("twincat_configure_axis", new() { ["axisPath"] = axis, ["axisType"] = "canopen_ds402" });
        Assert.DoesNotContain("[Error]", configured, StringComparison.Ordinal);
        string before = (await StatusAsync()).GetProperty("activeVariant").GetString() ?? string.Empty;

        foreach (string item in new[] { axis, FixtureLayout.EtherCatMasterPath })
        {
            await SetSimulationAsync(item, machine, false);
            var rows = await SetSimulationAsync(item, sim, true);
            Assert.True(rows[sim].GetProperty("simulation").GetBoolean(), item);
            Assert.False(rows[machine].GetProperty("simulation").GetBoolean(), item);
            Assert.Equal(before, (await StatusAsync()).GetProperty("activeVariant").GetString());

            rows = await SetSimulationAsync(item, sim, false);
            Assert.False(rows[sim].GetProperty("simulation").GetBoolean(), item);
        }
    }
}
