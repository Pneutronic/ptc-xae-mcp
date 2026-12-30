using System.ComponentModel;
using ModelContextProtocol.Server;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.WinForms;

// Forcing I/O channels for a guided I/O check.
//
// ASYMMETRIC SURFACE: a client proposes a channel list, sets within the list a human released and releases. Opening and
// extending the release window have no MCP binding (IoForceCoordinator.Approve / Extend, host window only), whatever the
// confirm mode of the access policy says. Pinned by IoForceSurfaceTests.
//
// RELEASE IS NOT DISPATCHED: it bypasses the McpDispatcher lock and the test gate, so a running call cannot delay it.
internal sealed partial class TwinCatMcpTools
{
    [McpServerTool(Name = "twincat_io_force_request", ReadOnly = false, Destructive = true)]
    [Description("Propose a list of digital I/O channels for forcing; sets NOTHING. " +
                 "Checks every channel and opens a popup in the host window, where a human releases exactly this list for 10 minutes " +
                 "(never by a tool, also with confirm: off). Refused as a whole when one channel is locked: TwinSAFE and FSoE, channels linked " +
                 "to anything but a PLC, drives, analog and other non-digital boxes, status data, unknown types. " +
                 "Waits for the answer. Returns JSON { requestId, status, channels: [{ path, box, direction, linkedTo }] }; status is 'approved', 'denied', " +
                 "'expired', 'superseded', 'ended' or, without an answer in time, 'pending': then call twincat_io_force_list with waitSeconds.")]
    public string IoForceRequest(
        [Description("1 to 200 channels: { path, expect?, interlockGroup? }. path is the tree path of the channel variable, e.g. " +
                     "'TIID^Device 1 (EtherCAT)^Term 1 (EK1100)^Term 3 (EL2024)^Channel 1^Output'. expect is what a person should see. " +
                     "Give both coils of one valve the same interlockGroup: they are never forced together.")] IoForceRequestItem[] channels,
        [Description("Why the channels are forced; the human reads it before releasing.")] string purpose,
        [Description("How many outputs may be forced at the same time. Default 1.")] int maxOutputs = 1,
        [Description("How long to wait for the human's answer in seconds: 0 to 120, default 60. The request itself stays open for 10 minutes.")] int waitSeconds = IoForceCoordinator.DefaultWaitSeconds,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_io_force_request", new { purpose, maxOutputs, waitSeconds, channels = channels?.Select(c => c.Path) }, () =>
            WaitSecondsError(waitSeconds)
            // Only the check needs the XAE; the wait runs without the dispatcher lock.
            ?? bridge.IoForce.WithAnswer(bridge.Dispatcher.Run(() => bridge.IoForce.Request(channels, purpose, maxOutputs)), waitSeconds, cancellationToken),
            cancellationToken);

    private static string? WaitSecondsError(int waitSeconds)
        => waitSeconds is < 0 or > IoForceCoordinator.MaxWaitSeconds
            ? $"[Error] waitSeconds must be 0 to {IoForceCoordinator.MaxWaitSeconds} (got {waitSeconds})."
            : null;

    [McpServerTool(Name = "twincat_io_force_set", ReadOnly = false, Destructive = true)]
    [Description("Force one channel of the released list: a forced output MOVES the machine. " +
                 "Needs the window a human opened for twincat_io_force_request. The force is read back in the XAE and in the process image over " +
                 "ADS; without proof it is released again and the answer is [Error]. It ends after holdSeconds, with the window or with " +
                 "twincat_io_force_release. While a force is active, tools that change the project or the target are refused. " +
                 "Returns JSON { forced, path, value, expect, releasesAtUtc }.")]
    public string IoForceSet(
        [Description("Tree path of a channel on the released list.")] string path,
        [Description("'1'/'true' or '0'/'false'.")] string value,
        [Description("Seconds until the force is released by itself: 1 to 60, default 30.")] int? holdSeconds = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_io_force_set", new { path, value, holdSeconds }, () =>
            bridge.Dispatcher.Run(() => bridge.IoForce.Set(path, value, holdSeconds)), cancellationToken);

    [McpServerTool(Name = "twincat_io_force_release", ReadOnly = false, Destructive = true)]
    [Description("Release one force of this server, or all of them; always allowed. " +
                 "The channel follows the PLC again, so an output may switch; an output no running PLC writes goes back to its value before the " +
                 "force. Read back in the XAE and over ADS; [Error] names every channel that may still be forced. Forces set by somebody else are never touched. Returns JSON { released: [path] }.")]
    public string IoForceRelease(
        [Description("Tree path of the forced channel. Omit to release every force of this server.")] string? path = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_io_force_release", new { path },
            () => bridge.IoForce.Release(path), cancellationToken, bypassGate: true);

    [McpServerTool(Name = "twincat_io_force_list", ReadOnly = true)]
    [Description("List the active I/O forces, the release window and its remaining time. " +
                 "Tells forces of this server, leftovers of an earlier run and foreign forces apart. Foreign forces are searched on the released " +
                 "list, or below scanPath. Returns JSON { window, pendingRequest, lastRequest: { requestId, status }, forces, foreignForces, foreignScan: { channelsRead, complete } }; " +
                 "a [Warn] line comes first when a channel may still be forced.")]
    public string IoForceList(
        [Description("Tree path below TIID to search for foreign forces, e.g. one terminal. Large trees are slow.")] string? scanPath = null,
        [Description("While a request waits for its human: how long to wait for the answer in seconds, 0 to 120, default 0.")] int waitSeconds = 0,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_io_force_list", new { scanPath, waitSeconds }, () =>
        {
            if (WaitSecondsError(waitSeconds) is { } error) return error;
            if (bridge.IoForce.PendingRequest is { } pending) bridge.IoForce.WaitForAnswer(pending.Id, waitSeconds, cancellationToken);
            return bridge.Dispatcher.Run(() => bridge.IoForce.List(scanPath));
        }, cancellationToken);

    [McpServerTool(Name = "twincat_io_watch", ReadOnly = true)]
    [Description("Wait until a digital I/O channel changes, and report every channel that changed. " +
                 "Reads the process image over ADS, without a PLC symbol. After the first change it reads on for settleMs, so a swapped or bridged " +
                 "channel shows up too. Returns JSON { changed, timedOut, changes: [{ path, from, to, atMs }], values, averageRoundMs }; a timeout " +
                 "is no error. Polled: a pulse shorter than averageRoundMs can be missed. For PLC symbols use twincat_ads_wait_until.")]
    public string IoWatch(
        [Description("Tree paths of the channel variables (at most 200). Omit for the inputs of the released list.")] string[]? paths = null,
        [Description("How long to wait for the first change in ms: 100 to 120000, default 30000.")] int timeoutMs = 30000,
        [Description("How long to read on after the first change in ms: 0 to 10000, default 500.")] int settleMs = 500,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_io_watch", new { paths, timeoutMs, settleMs }, () =>
        {
            if (timeoutMs is < 100 or > 120000) return $"[Error] timeoutMs must be 100 to 120000 (got {timeoutMs}).";
            if (settleMs is < 0 or > 10000) return $"[Error] settleMs must be 0 to 10000 (got {settleMs}).";
            // Only the lookup needs the XAE; the wait runs without the dispatcher lock, so a force can be set meanwhile.
            IReadOnlyList<(string Path, IoImageAddress Address)> channels = [];
            string found = bridge.Dispatcher.Run(() =>
            {
                channels = bridge.IoForce.ResolveWatch(paths, out string? error);
                return error ?? string.Empty;
            });
            return found.Length > 0 ? found : bridge.IoForce.Watch(channels, timeoutMs, settleMs, cancellationToken);
        }, cancellationToken);
}
