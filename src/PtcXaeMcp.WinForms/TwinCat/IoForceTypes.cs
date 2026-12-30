namespace PtcXaeMcp.WinForms.TwinCat;

// Forcing I/O channels for a guided I/O check. Invariant: an MCP client may propose, set within the released list and
// release, but only a human in the host window opens or extends the release window (IoForceCoordinator.Approve / Extend
// have no MCP binding).

/// <summary>One channel a client wants to force, as given in the request.</summary>
/// <param name="Path">Tree path of the channel variable below TIID.</param>
/// <param name="Expect">What a human should see (lamp, cylinder), shown in the release.</param>
/// <param name="InterlockGroup">Outputs of the same group are never forced at the same time (both coils of one valve).</param>
internal sealed record IoForceRequestItem(string Path, string? Expect, string? InterlockGroup);

/// <summary>Where the process image of a channel is read over ADS, on the AMS NetId of the target.</summary>
internal sealed record IoImageAddress(int Port, uint IndexGroup, uint IndexOffset, int Length);

/// <summary>The channel variable as its tree item XML describes it.</summary>
internal sealed record IoChannelXml(string DataType, int BitSize, bool IsOutput, string? ForceValue, IoImageAddress? Address);

/// <summary>A checked channel of a request.</summary>
internal sealed record IoForceChannel(
    string Path,
    string BoxPath,
    string Article,
    string DataType,
    bool IsOutput,
    IReadOnlyList<string> LinkedTo,
    IoImageAddress Address,
    string? Expect,
    string? InterlockGroup);

internal enum IoForceRequestState { Pending, Approved, Denied, Superseded, Expired }

/// <summary>A channel list bound to one target system, waiting for or holding a human's release.</summary>
internal sealed record IoForceRequest(
    string Id,
    string Purpose,
    string Target,
    int MaxOutputs,
    IReadOnlyList<IoForceChannel> Channels,
    IoForceRequestState State,
    DateTime CreatedUtc,
    DateTime ExpiresUtc)
{
    public int InputCount => Channels.Count(c => !c.IsOutput);
    public int OutputCount => Channels.Count(c => c.IsOutput);
}

/// <summary>A force this host set (or was about to set) and has not proven released.</summary>
/// <param name="Leftover">Read from the journal of an earlier run.</param>
/// <param name="Address">Where the release is proven on the target.</param>
/// <param name="Before">The value before the force: an output no running PLC writes goes back to it.</param>
/// <param name="LinkedTo">The PLC variables of the channel.</param>
/// <param name="ReleaseError">Why the last attempt to release it failed; null while it is simply active.</param>
internal sealed record IoForceEntry(
    string Path,
    string Target,
    string Value,
    bool IsOutput,
    string? InterlockGroup,
    DateTime SetUtc,
    DateTime ReleaseAtUtc,
    bool Leftover = false,
    string? ReleaseError = null,
    IoImageAddress? Address = null,
    bool? Before = null,
    IReadOnlyList<string>? LinkedTo = null);
