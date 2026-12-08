using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace PtcXaeMcp.WinForms.Mcp;

/// <summary>
/// Keeps a long synchronous tool call alive for clients that give up after a fixed idle time
/// (300 s) by sending an MCP progress notification at a fixed interval while the body runs.
/// Only active when the client sent a progress token; best-effort, never throws into the tool.
/// </summary>
internal static class ProgressHeartbeat
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    internal static string Run(RequestContext<CallToolRequestParams>? context, string message, Func<string> body)
    {
        var server = context?.Server;
        var token = context?.Params?.ProgressToken;
        if (server is null || token is null)
            return body();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        float tick = 0;
        using var timer = new System.Threading.Timer(_ =>
        {
            try
            {
                tick++;
                _ = server.NotifyProgressAsync(token.Value, new ProgressNotificationValue
                {
                    Progress = tick,
                    Message = $"{message} ({sw.Elapsed.TotalSeconds:F0} s)",
                }).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (Exception) { /* observability only */ }
        }, null, Interval, Interval);
        return body();
    }
}
