namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// twincat_plc_refresh_contexts: lets the XAE read the task contexts (cycle time, priority) of PLC instances again, through
/// <see cref="PlcContextRefresher"/>. Refusals come before the logout; the result is read back from a fresh ProduceXml.
/// </summary>
internal sealed class PlcContextCoordinator(ITwinCatSession session, Action<TimeSpan>? sleep = null)
{
    public string Refresh(string? plc)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        List<string> instances;
        try { instances = PlcContextRefresher.ListInstances(session); }
        catch (Exception ex) { return McpErrors.EnsureError($"The PLC instances could not be listed: {ComCall.Describe(ex).Replace("[Error] ", "")}"); }
        if (instances.Count == 0) return "[Error] The project has no PLC instance (TIPC). Nothing was changed.";

        if (!string.IsNullOrWhiteSpace(plc))
        {
            string wanted = plc.Trim();
            var matches = instances.Where(i =>
                string.Equals(i, wanted, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(i.Split('^')[1], wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                return $"[Error] No PLC instance '{wanted}'. Instances: {string.Join(", ", instances.Select(i => $"'{i}'"))}. Nothing was changed.";
            instances = matches;
        }

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        var refresher = new PlcContextRefresher(session, sleep);
        var lines = new List<string>();
        var warns = new List<string>();
        int refreshed = 0;
        foreach (string instance in instances)
        {
            try
            {
                var r = refresher.Refresh(instance);
                if (r.Problem is not null) warns.Add($"[Warn] PLC instance '{instance}': {r.Problem}.");
                if (r.LeftDisabled || r.Problem is not null && r.Before == r.After) continue;
                refreshed++;
                lines.Add($"PLC instance '{instance}': task contexts read again by the XAE (read-back): {Describe(r.Before, r.After)}.");
            }
            catch (Exception ex) when (!ComCall.IsBusy(ex))
            {
                warns.Add($"[Warn] PLC instance '{instance}': {ComCall.Describe(ex).Replace("[Error] ", "")}");
            }
        }

        if (refreshed == 0)
            return $"[Error] No PLC instance was refreshed; nothing was saved.{Environment.NewLine}{string.Join(Environment.NewLine, warns)}";

        string save;
        try { session.SaveAll(); save = "saved"; }
        catch (Exception ex) { save = $"save failed: {ComCall.Describe(ex)} — call twincat_save_project"; }
        var result = new List<string>(lines) { $"Project {save}. Takes effect with the next Activate Configuration (twincat_activate_config)." };
        result.AddRange(warns);
        return string.Join(Environment.NewLine, result);
    }

    private static string Describe(IReadOnlyList<PlcInstanceContext> before, IReadOnlyList<PlcInstanceContext> after)
    {
        var parts = new List<string>();
        foreach (var a in after)
        {
            var b = before.FirstOrDefault(x => string.Equals(x.TaskName, a.TaskName, StringComparison.OrdinalIgnoreCase));
            string now = Fmt(a.CycleTimeNs);
            parts.Add(b?.CycleTimeNs == a.CycleTimeNs ? $"'{a.TaskName}' {now} (unchanged)" : $"'{a.TaskName}' {Fmt(b?.CycleTimeNs)} -> {now}");
        }
        return parts.Count == 0 ? "no task context" : string.Join("; ", parts);
    }

    private static string Fmt(ulong? ns) =>
        ns is ulong v ? PlcTaskCoordinator.DescribeCycle((uint)Math.Min(v / 100, uint.MaxValue)) : "<unreadable>";
}
