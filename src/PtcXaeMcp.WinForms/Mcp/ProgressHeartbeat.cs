using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Diagnostics;

namespace PtcXaeMcp.WinForms.Mcp;

/// <summary>
/// Keeps a long tool call alive by sending an MCP progress notification at a fixed interval while it runs. Clients give
/// up on a silent call: some after 300 s without data, and Claude Code after 60 s without response headers. On protocol
/// revision 2026-07-28 the MCP SDK sends the headers only with the first message, so there every call longer than that
/// needs one. Only active when the client sent a progress token; best-effort, never throws into the tool.
/// </summary>
internal static class ProgressHeartbeat
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private sealed class Beat(string message)
    {
        public volatile string Message = message;
    }

    private static readonly AsyncLocal<Beat?> Current = new();

    /// <summary>The call-tool filter around everything else, so waiting for a human counts as running too.</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => Filter(next, Interval);

    internal static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next, TimeSpan interval) =>
        async (context, cancellationToken) =>
        {
            if (context.Server is not { } server || context.Params is not { ProgressToken: { } token } call)
                return await next(context, cancellationToken);

            var beat = new Beat($"{call.Name} running");
            Current.Value = beat;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var sending = SendAsync(server, token, beat, interval, stop.Token);
            try
            {
                return await next(context, cancellationToken);
            }
            finally
            {
                // No notification may follow the result; a write stuck on a dead connection must not hold it back.
                await stop.CancelAsync();
                await Task.WhenAny(sending, Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None));
            }
        };

    /// <summary>Runs the body of a tool whose progress has a better text than the tool's name.</summary>
    internal static string Run(string message, Func<string> body)
    {
        if (Current.Value is { } beat) beat.Message = message;
        return body();
    }

    private static async Task SendAsync(McpServer server, ProgressToken token, Beat beat, TimeSpan interval, CancellationToken stop)
    {
        var running = Stopwatch.StartNew();
        try
        {
            for (float tick = 1; ; tick++)
            {
                await Task.Delay(interval, stop).ConfigureAwait(false);
                // Never cancelled: in MCP SDK 2.5.0 a cancelled write garbles the next message, here the result (csharp-sdk issue 2158).
                await server.NotifyProgressAsync(token, new ProgressNotificationValue
                {
                    Progress = tick,
                    Message = $"{beat.Message} ({running.Elapsed.TotalSeconds:F0} s)",
                }, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The call ended or its client is gone: observability only.
        }
    }
}
