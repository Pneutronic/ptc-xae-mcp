using System.Globalization;
namespace PtcXaeMcp.WinForms.TwinCat;

// Orchestrates the run-control and boot-project tools. Deliberately does NOT
// call SessionGuards.RequireOpenSolution for start/stop: those talk ADS to the
// runtime, not to the XAE project, and must work when no solution is loaded
// (e.g. after a download from another session). ActivateBootProject does need
// the project, because it acts on the PLC project node.
internal sealed class PlcControlCoordinator(ITwinCatSession session)
{
    public string PlcStart(string? amsNetId, int adsPort)
    {
        var r = session.PlcStart(amsNetId, adsPort);
        return Format(r);
    }

    public string PlcStop(string? amsNetId, int adsPort)
    {
        var r = session.PlcStop(amsNetId, adsPort);
        return Format(r);
    }

    private static string Format(PlcRunControlResult r) =>
        r.Success
            ? $"{r.Message} (target {r.AmsNetId}:{r.AdsPort})"
            : r.Message.StartsWith("[Error]", StringComparison.Ordinal)
                ? r.Message
                : $"[Error] {r.Message}";

    /// <summary>Issue #135: read or set BootProjectAutostart of one PLC project.</summary>
    public string BootAutostart(string? plcProjectName, bool? enable)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        PlcBootAutostartResult r;
        try { r = session.PlcBootAutostart(plcProjectName, enable); }
        catch (InvalidOperationException ex) { return $"[Error] {ex.Message}"; }
        if (McpErrors.IsError(r.Message)) return r.Message;

        string plc = $"'{r.PlcName}'{(r.AdsPort is { } p ? $" (ADS port {p.ToString(CultureInfo.InvariantCulture)})" : "")}";
        return r.Message switch
        {
            "read" => $"Autostart Boot Project of {plc}: {r.After}.",
            "unchanged" => $"Autostart Boot Project of {plc} is already {r.After}; nothing changed.",
            _ => $"Autostart Boot Project of {plc} set {r.Before} → {r.After} (read back, saved). " +
                 "It takes effect on the target with the next twincat_activate_config.",
        };
    }

    public string ActivateBootProject(bool dryRun)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        BootProjectResult r;
        try { r = session.ActivateBootProject(dryRun); }
        catch (Exception ex) { return $"[Error] {ex.Message}"; }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(r.Message);
        if (r.Probed.Count > 0)
        {
            sb.AppendLine("Probed Automation-Interface members:");
            foreach (var p in r.Probed) sb.AppendLine(CultureInfo.InvariantCulture, $"  {p}");
        }
        return sb.ToString().TrimEnd();
    }
}
