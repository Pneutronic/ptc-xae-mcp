using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using PtcXaeMcp.WinForms.Mcp;

namespace PtcXaeMcp.Tests;

/// <summary>
/// What a client on protocol revision 2026-07-28 loses with its session and gets back another way, seen on the wire: an
/// early sign of life of a long call, the notice of a changed tool list, its place in the client registry.
/// </summary>
public sealed class SessionlessClientTests : IAsyncLifetime
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(200);

    private readonly CancellationTokenSource _hostStops = new();
    private readonly McpSessionRegistry _registry = new();
    private readonly HttpClient _http = new() { Timeout = Deadline };
    private ToolListSubscriptions _subscriptions = null!;
    private WebApplication _app = null!;
    private string _url = "";

    [McpServerToolType]
    public sealed class SlowTools
    {
        /// <summary>Ends both tools; a test that waits for a sign of life sets it only after it has seen one.</summary>
        internal static TaskCompletionSource Release = new();

        [McpServerTool(Name = "silent")]
        public static async Task<string> Silent(CancellationToken cancellationToken)
        {
            await Release.Task.WaitAsync(cancellationToken);
            return "done";
        }

        [McpServerTool(Name = "named")]
        public static string Named() => ProgressHeartbeat.Run("Build running", () =>
        {
            Release.Task.Wait(Deadline);
            return "built";
        });
    }

    public async Task InitializeAsync()
    {
        SlowTools.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _subscriptions = new ToolListSubscriptions(_hostStops.Token);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddMcpServer(o => o.Capabilities = new() { Tools = new() { ListChanged = true } })
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.StatefulForInitializeClients)
            .WithTools<SlowTools>()
            .WithSubscriptionsListenHandler(_subscriptions.HandleAsync)
            .WithRequestFilters(filters =>
            {
                filters.AddCallToolFilter(next => ProgressHeartbeat.Filter(next, Beat));
                filters.AddCallToolFilter(next => McpSessionTracker.CallFilter(_registry, next));
                filters.AddListToolsFilter(next => McpSessionTracker.ListFilter(_registry, next));
            });
        _app = builder.Build();
        _app.MapMcp("/");
        await _app.StartAsync();
        _url = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    public async Task DisposeAsync()
    {
        SlowTools.Release.TrySetResult();
        await _hostStops.CancelAsync();
        _http.Dispose();
        await _app.DisposeAsync();
        _hostStops.Dispose();
    }

    private async Task<HttpResponseMessage> PostAsync(string method, string parameters, string? name = null, bool progress = false)
    {
        string meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"," +
                      "\"io.modelcontextprotocol/clientInfo\":{\"name\":\"raw\",\"version\":\"7\"}," +
                      "\"io.modelcontextprotocol/clientCapabilities\":{}" + (progress ? ",\"progressToken\":\"p1\"" : "") + "}";
        string body = $"{{\"jsonrpc\":\"2.0\",\"id\":42,\"method\":\"{method}\",\"params\":{{{parameters}{(parameters.Length > 0 ? "," : "")}{meta}}}}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, _url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", method);
        if (name is not null) request.Headers.Add("Mcp-Name", name);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).WaitAsync(Deadline);
        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}");
        return response;
    }

    private Task<HttpResponseMessage> CallAsync(string tool, bool progress) =>
        PostAsync("tools/call", $"\"name\":\"{tool}\",\"arguments\":{{}}", tool, progress);

    private static async Task<string> NextEventAsync(StreamReader stream)
    {
        while (await stream.ReadLineAsync().WaitAsync(Deadline) is { } line)
            if (line.StartsWith("data: ", StringComparison.Ordinal)) return line[6..];
        return "(end)";
    }

    /// <summary>Claude Code gives a call 60 s to answer with headers; without the filter they come with the result.</summary>
    [Fact]
    public async Task ACallThatStaysSilent_SendsItsHeadersBeforeItEnds()
    {
        using var response = await CallAsync("silent", progress: true); // returns with the headers, the tool still waits
        using var stream = new StreamReader(await response.Content.ReadAsStreamAsync());

        string first = await NextEventAsync(stream);
        Assert.Contains("notifications/progress", first, StringComparison.Ordinal);
        Assert.Contains("silent running", first, StringComparison.Ordinal);

        SlowTools.Release.SetResult();
        string last = first;
        while (last.Contains("notifications/progress", StringComparison.Ordinal)) last = await NextEventAsync(stream);
        Assert.Contains("done", last, StringComparison.Ordinal);
        Assert.Equal("(end)", await NextEventAsync(stream)); // nothing follows the result
    }

    [Fact]
    public async Task AToolsOwnProgressText_ReplacesItsName()
    {
        using var response = await CallAsync("named", progress: true);
        using var stream = new StreamReader(await response.Content.ReadAsStreamAsync());

        string beat = await NextEventAsync(stream);
        while (beat.Contains("named running", StringComparison.Ordinal)) beat = await NextEventAsync(stream); // sent before the body began
        Assert.Contains("Build running", beat, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAProgressToken_NoProgressIsSent()
    {
        _ = Task.Delay(Beat * 3).ContinueWith(_ => SlowTools.Release.TrySetResult(), TaskScheduler.Default);
        using var response = await CallAsync("named", progress: false);
        string all = await response.Content.ReadAsStringAsync().WaitAsync(Deadline);

        Assert.DoesNotContain("notifications/progress", all, StringComparison.Ordinal);
        Assert.Contains("built", all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOpenListenRequest_HearsThatTheToolListChanged_AndEndsWithTheHost()
    {
        using var response = await PostAsync("subscriptions/listen", "\"notifications\":{\"toolsListChanged\":true,\"promptsListChanged\":true}");
        using var stream = new StreamReader(await response.Content.ReadAsStreamAsync());

        string acknowledged = await NextEventAsync(stream);
        Assert.Contains("notifications/subscriptions/acknowledged", acknowledged, StringComparison.Ordinal);
        Assert.Contains("\"toolsListChanged\":true", acknowledged, StringComparison.Ordinal);
        Assert.DoesNotContain("promptsListChanged", acknowledged, StringComparison.Ordinal);

        for (int i = 0; i < 2; i++)
        {
            _subscriptions.Notify();
            string changed = await NextEventAsync(stream);
            Assert.Contains("notifications/tools/list_changed", changed, StringComparison.Ordinal);
            Assert.Contains("\"io.modelcontextprotocol/subscriptionId\":42", changed, StringComparison.Ordinal);
        }

        await _hostStops.CancelAsync();
        Assert.Contains("\"result\"", await NextEventAsync(stream), StringComparison.Ordinal);
        Assert.Equal(0, _subscriptions.Count);
    }

    [Fact]
    public async Task AListenRequestForNothingOnOffer_EndsAtOnce()
    {
        using var response = await PostAsync("subscriptions/listen", "\"notifications\":{\"resourcesListChanged\":true}");
        string all = await response.Content.ReadAsStringAsync().WaitAsync(Deadline);

        Assert.Contains("notifications/subscriptions/acknowledged", all, StringComparison.Ordinal);
        Assert.Contains("\"result\"", all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClientThatLeaves_ClosesItsStream()
    {
        var response = await PostAsync("subscriptions/listen", "\"notifications\":{\"toolsListChanged\":true}");
        Assert.Equal(1, _subscriptions.Count);
        response.Dispose();

        for (int i = 0; i < 100 && _subscriptions.Count > 0; i++) await Task.Delay(50);
        Assert.Equal(0, _subscriptions.Count);
    }

    [Fact]
    public async Task AClientWithoutASession_IsCountedOnce()
    {
        SlowTools.Release.SetResult();
        (await PostAsync("tools/list", "")).Dispose();
        (await CallAsync("named", progress: false)).Dispose();

        var client = Assert.Single(_registry.Snapshot());
        Assert.Equal("raw", client.ClientName);
        Assert.Equal("7", client.ClientVersion);
        Assert.Equal("2026-07-28", client.NegotiatedProtocolVersion);
        Assert.Equal("none (raw 7)", client.SessionId);
    }
}
