namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Lets the XAE read the task contexts of PLC instances again: the instance is disabled and enabled again through ConsumeXml
/// (<c>&lt;Disabled&gt;true</c>, then <c>false</c>). While it is disabled the XAE takes the values (cycle time, priority) of
/// the tasks the instance runs in. Nothing is written into the Contexts list by this class. The instance is always enabled
/// again (also after an error); the XAE reloads for a moment after the disable, so lookups are retried.
/// </summary>
internal sealed class PlcContextRefresher(ITwinCatSession session, Action<TimeSpan>? sleep = null)
{
    private const int Attempts = 15;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private readonly Action<TimeSpan> sleep = sleep ?? Thread.Sleep;

    /// <summary>Outcome for one instance; <see cref="Problem"/> is null when the instance was refreshed and is enabled again.</summary>
    internal sealed record Result(string Instance, IReadOnlyList<PlcInstanceContext> Before, IReadOnlyList<PlcInstanceContext> After,
        string? Problem, bool LeftDisabled);

    /// <summary>Every PLC instance below TIPC (ItemType 57), as tree paths.</summary>
    public static List<string> ListInstances(ITwinCatSession session)
    {
        var instances = new List<string>();
        foreach (var plc in session.ListAllTreeChildren("TIPC"))
        {
            string plcPath = $"TIPC^{plc.Name}";
            instances.AddRange(session.ListAllTreeChildren(plcPath)
                .Where(c => c.ItemType == PlcInstanceContextXml.InstanceItemType)
                .Select(c => $"{plcPath}^{c.Name}"));
        }
        return instances;
    }

    public Result Refresh(string instance)
    {
        string before = session.ProduceTreeItemXml(instance);
        var beforeCtx = PlcInstanceContextXml.Parse(before, instance);
        if (PlcInstanceContextXml.IsDisabled(before) != false)
            return new Result(instance, beforeCtx, beforeCtx,
                PlcInstanceContextXml.IsDisabled(before) == true
                    ? "the instance is disabled; it was not touched"
                    : "its Disabled flag cannot be read; it was not touched", false);

        string? problem = null;
        try { session.ConsumeTreeItemXml(instance, PlcInstanceContextXml.DisabledPayload(true)); }
        catch (Exception ex) when (!ComCall.IsBusy(ex)) { problem = $"the XAE refused to disable it ({ComCall.Describe(ex).Replace("[Error] ", "")})"; }

        // Always enable again; the XAE reloads for a moment after the disable.
        string? after = null;
        Exception? last = null;
        for (int i = 0; i < Attempts; i++)
        {
            try
            {
                string now = session.ProduceTreeItemXml(instance);
                if (PlcInstanceContextXml.IsDisabled(now) == true)
                {
                    session.ConsumeTreeItemXml(instance, PlcInstanceContextXml.DisabledPayload(false));
                    now = session.ProduceTreeItemXml(instance);
                }
                if (PlcInstanceContextXml.IsDisabled(now) == false) { after = now; break; }
                last = new InvalidOperationException("the Disabled flag did not go back to false");
            }
            catch (Exception ex) when (!ComCall.IsBusy(ex)) { last = ex; }
            if (i < Attempts - 1) sleep(Pause);
        }

        if (after is null)
            return new Result(instance, beforeCtx, beforeCtx,
                $"the instance could not be enabled again ({(last is null ? "unknown" : ComCall.Describe(last).Replace("[Error] ", ""))}); " +
                "enable it in the XAE (PLC instance > Disabled) before anything else", true);
        return new Result(instance, beforeCtx, PlcInstanceContextXml.Parse(after, instance), problem, false);
    }
}
