using ModelContextProtocol.Protocol;

namespace PtcXaeMcp.McpTests;

/// <summary>The I/O force tools over the wire: annotations, no way to open the window, refusal without a released list.</summary>
public partial class McpServerTests
{
    [SkippableFact]
    public async Task IoForceTools_HaveTheirAnnotations_AndNoneOpensTheWindow()
    {
        SkipIfNotReachable();

        var tools = (await _client!.ListToolsAsync()).Where(t => t.Name.StartsWith("twincat_io_force_", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            ["twincat_io_force_list", "twincat_io_force_release", "twincat_io_force_request", "twincat_io_force_set"],
            tools.Select(t => t.Name).Order());
        foreach (var tool in tools)
            Assert.Equal(tool.Name == "twincat_io_force_list", tool.ProtocolTool.Annotations?.ReadOnlyHint ?? false);
    }

    [SkippableFact]
    public async Task IoForceSet_IsRefusedWithoutAReleasedList()
    {
        SkipIfNotReachable();

        string text = string.Concat((await CallToolAsync("twincat_io_force_set", new() { ["path"] = "TIID^No^Such^Output", ["value"] = "1" })).Content.OfType<TextContentBlock>().Select(c => c.Text));
        Assert.StartsWith("[Error]", text);
    }

    [SkippableFact]
    public async Task IoForceRelease_WithoutAForce_ReleasesNothing()
    {
        SkipIfNotReachable();

        string text = string.Concat((await CallToolAsync("twincat_io_force_release", new() { ["path"] = "TIID^No^Such^Output" })).Content.OfType<TextContentBlock>().Select(c => c.Text));
        Assert.Contains("not forced by this server", text);
    }
}
