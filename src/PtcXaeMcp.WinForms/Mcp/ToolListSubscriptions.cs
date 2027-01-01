using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace PtcXaeMcp.WinForms.Mcp;

/// <summary>
/// The open <c>subscriptions/listen</c> streams of clients without a session (protocol revision 2026-07-28). Such a
/// client cannot be told on a session that its tool list changed; it holds this request open instead and gets the
/// notification as part of the answer. Only the tool list is offered, nothing else here ever changes.
/// </summary>
internal sealed class ToolListSubscriptions(CancellationToken hostStopping)
{
    private readonly ConcurrentDictionary<Guid, Channel<bool>> _open = new();

    /// <summary>Streams that wait for a change.</summary>
    public int Count => _open.Count;

    /// <summary>Wakes every open stream. Changes that come faster than a client reads are told once.</summary>
    public void Notify()
    {
        foreach (var stream in _open.Values) stream.Writer.TryWrite(true);
    }

    /// <summary>The handler of <c>subscriptions/listen</c>: acknowledges, then lasts until the client or the host ends it.</summary>
    public async ValueTask<EmptyResult> HandleAsync(RequestContext<SubscriptionsListenRequestParams> context, CancellationToken cancellationToken)
    {
        bool tools = context.Params.Notifications.ToolsListChanged == true;
        var id = Guid.NewGuid();
        var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        // Registered before the acknowledgement: a change right after it must not get lost.
        if (tools) _open[id] = changes;
        try
        {
            await SendAsync(context, NotificationMethods.SubscriptionsAcknowledgedNotification,
                new SubscriptionsAcknowledgedNotificationParams { Notifications = new() { ToolsListChanged = tools ? true : null } });
            if (!tools) return new EmptyResult();

            using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, hostStopping);
            try
            {
                await foreach (bool _ in changes.Reader.ReadAllAsync(ends.Token))
                    await SendAsync(context, NotificationMethods.ToolListChangedNotification, null);
            }
            catch (OperationCanceledException) when (ends.IsCancellationRequested)
            {
                // The client left or the host closes: the normal end of a stream.
            }
            return new EmptyResult();
        }
        finally
        {
            _open.TryRemove(id, out _);
        }
    }

    private static Task SendAsync(RequestContext<SubscriptionsListenRequestParams> context, string method,
        SubscriptionsAcknowledgedNotificationParams? content)
    {
        var body = content is null
            ? new JsonObject()
            : JsonSerializer.SerializeToNode(content, McpJsonUtilities.DefaultOptions)!.AsObject();
        // Every notification of the stream names the request it belongs to.
        body["_meta"] = new JsonObject
        {
            [MetaKeys.SubscriptionId] = context.JsonRpcRequest.Id.Id switch
            {
                string text => JsonValue.Create(text),
                long number => JsonValue.Create(number),
                _ => null,
            },
        };
        // Never cancelled: in MCP SDK 2.5.0 a cancelled write garbles the next message (csharp-sdk issue 2158).
        return context.Server.SendMessageAsync(new JsonRpcNotification { Method = method, Params = body }, CancellationToken.None);
    }
}
