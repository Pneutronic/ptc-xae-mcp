using System.Globalization;
using System.Text.Json;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// twincat_realtime_settings / twincat_set_base_time: the real-time base time of SYSTEM > Real-Time (TIRS), per real-time CPU.
/// Every task cycle time is a whole multiple of the base time, so a new base time is refused while a task's cycle time is not
/// a multiple of it. Every refusal comes before the logout and before anything changes; the written value is read back from a
/// fresh ProduceXml.
/// </summary>
internal sealed class RealtimeCoordinator(ITwinCatSession session)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ---- twincat_realtime_settings ----------------------------------------------------------

    public string Settings()
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        RealtimeSettings? settings;
        try { settings = RealtimeSettingsXml.Parse(session.ProduceTreeItemXml(RealtimeSettingsXml.TreePath)); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        if (settings is null)
            return $"[Error] The real-time settings ({RealtimeSettingsXml.TreePath}) carry no RTimeSetDef in their XML.";

        string summary = settings.Cpus.Count == 0
            ? "No real-time CPU in the real-time settings."
            : $"{settings.Cpus.Count} real-time CPU(s); base time {string.Join(", ", settings.Cpus.Select(c => $"CPU {c.Id}: {RealtimeSettingsXml.Describe(c.BaseTime100ns)}"))}.";
        var json = JsonSerializer.Serialize(new
        {
            affinity = settings.Affinity,
            maxCpus = settings.MaxCpus,
            cpus = settings.Cpus.Select(c => new
            {
                id = c.Id,
                baseTimeMs = c.BaseTime100ns is uint b ? b / PlcTaskCoordinator.TicksPerMs : (double?)null,
                baseTime100ns = c.BaseTime100ns,
                loadLimitPercent = c.LoadLimit,
            }),
            allowedBaseTimesMs = AllowedMs(),
        }, JsonOpts);
        return summary + Environment.NewLine + json;
    }

    // ---- twincat_set_base_time --------------------------------------------------------------

    public string SetBaseTime(double baseTimeMs, int? cpu)
    {
        var tickError = TryBaseTimeTicks(baseTimeMs, out uint ticks);
        if (tickError is not null) return tickError;

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        RealtimeSettings? settings;
        List<TaskCoordinator.TaskEntry> tasks;
        var warnings = new List<string>();
        try
        {
            settings = RealtimeSettingsXml.Parse(session.ProduceTreeItemXml(RealtimeSettingsXml.TreePath));
            tasks = new TaskCoordinator(session).ReadAll(warnings);
        }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        if (settings is null)
            return $"[Error] The real-time settings ({RealtimeSettingsXml.TreePath}) carry no RTimeSetDef in their XML. Nothing was changed.";

        var target = ResolveCpu(settings, cpu, out error);
        if (target is null) return error!;

        foreach (var t in tasks.Where(t => t.Settings.CycleTime100ns is null))
            warnings.Add($"[Warn] The cycle time of task '{t.Settings.Name}' is unreadable; whether the base time divides it was not checked.");

        var inexact = InexactTasks(tasks, ticks);
        if (inexact.Count > 0)
            return $"[Error] Base time {RealtimeSettingsXml.Describe(ticks)} does not divide the cycle time of {string.Join(", ", inexact)}. " +
                   "Every task cycle time must be a whole multiple of the base time: change those tasks first with twincat_task_configure. " +
                   "Nothing was changed.";

        if (target.BaseTime100ns == ticks)
            return $"Base time of CPU {target.Id} is already {RealtimeSettingsXml.Describe(ticks)}. Nothing was changed.";

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        try { session.ConsumeTreeItemXml(RealtimeSettingsXml.TreePath, RealtimeSettingsXml.BuildBaseTime(target.Id, ticks)); }
        catch (Exception ex)
        {
            return McpErrors.EnsureError($"Setting the base time of CPU {target.Id} failed: {ComCall.Describe(ex).Replace("[Error] ", "")} " +
                                         "The project was not saved.");
        }

        RealtimeCpu? after;
        try { after = RealtimeSettingsXml.Parse(session.ProduceTreeItemXml(RealtimeSettingsXml.TreePath))?.Cpus.FirstOrDefault(c => c.Id == target.Id); }
        catch (Exception ex) { return McpErrors.EnsureError($"The base time could not be read back: {ComCall.Describe(ex).Replace("[Error] ", "")} The project was not saved."); }
        if (after?.BaseTime100ns != ticks)
            return $"[Error] The XAE did not take base time {RealtimeSettingsXml.Describe(ticks)} for CPU {target.Id}: the read-back shows " +
                   $"{RealtimeSettingsXml.Describe(after?.BaseTime100ns)}. The project was not saved.";

        string save;
        try { session.SaveAll(); save = "saved"; }
        catch (Exception ex) { save = $"save failed: {ComCall.Describe(ex)} — call twincat_save_project"; }

        var lines = new List<string>
        {
            $"Changed base time of real-time CPU {target.Id} (read-back): {RealtimeSettingsXml.Describe(target.BaseTime100ns)} -> {RealtimeSettingsXml.Describe(ticks)}.",
            $"Project {save}. Takes effect with the next Activate Configuration (twincat_activate_config).",
        };
        if (settings.Cpus.Count > 1)
            lines.Add($"[Warn] The project has {settings.Cpus.Count} real-time CPUs; only CPU {target.Id} changed. The cycle times were " +
                      "checked against every task, whichever CPU it runs on.");
        lines.AddRange(warnings);
        return string.Join(Environment.NewLine, lines);
    }

    // ---- helpers (unit-tested) --------------------------------------------------------------

    /// <summary>Null and the base time in 100 ns units, or the "[Error] ..." for a value the XAE does not offer.</summary>
    internal static string? TryBaseTimeTicks(double baseTimeMs, out uint ticks)
    {
        ticks = 0;
        string allowed = $"Allowed: {string.Join(", ", AllowedMs().Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)))} ms.";
        if (double.IsNaN(baseTimeMs) || double.IsInfinity(baseTimeMs) || baseTimeMs <= 0)
            return $"[Error] baseTimeMs must be greater than 0 (got {baseTimeMs.ToString(CultureInfo.InvariantCulture)}). {allowed} Nothing was changed.";
        double exact = baseTimeMs * PlcTaskCoordinator.TicksPerMs;
        double rounded = Math.Round(exact);
        if (Math.Abs(exact - rounded) > 1e-6 || rounded > uint.MaxValue || !RealtimeSettingsXml.AllowedBaseTimes100ns.Contains((uint)rounded))
            return $"[Error] baseTimeMs {baseTimeMs.ToString(CultureInfo.InvariantCulture)} is not a base time the XAE offers. {allowed} Nothing was changed.";
        ticks = (uint)rounded;
        return null;
    }

    /// <summary>"Name (cycle)" of every task whose cycle time is not a whole multiple of <paramref name="baseTicks"/>.</summary>
    internal static List<string> InexactTasks(IEnumerable<TaskCoordinator.TaskEntry> tasks, uint baseTicks) =>
        tasks.Where(t => t.Settings.CycleTime100ns is uint c && c % baseTicks != 0)
             .Select(t => $"{t.Settings.Name} ({PlcTaskCoordinator.DescribeCycle(t.Settings.CycleTime100ns)})")
             .ToList();

    // cpu given: that CPU must exist. Omitted: the only CPU, else refused.
    internal static RealtimeCpu? ResolveCpu(RealtimeSettings settings, int? cpu, out string? error)
    {
        error = null;
        string ids = settings.Cpus.Count == 0 ? "none" : string.Join(", ", settings.Cpus.Select(c => c.Id.ToString(CultureInfo.InvariantCulture)));
        if (cpu is int wanted)
        {
            var found = settings.Cpus.FirstOrDefault(c => c.Id == wanted);
            if (found is null)
                error = $"[Error] No real-time CPU {wanted} in the real-time settings (configured: {ids}). Nothing was changed.";
            return found;
        }
        if (settings.Cpus.Count == 1) return settings.Cpus[0];
        error = settings.Cpus.Count == 0
            ? "[Error] The real-time settings list no real-time CPU. Nothing was changed."
            : $"[Error] The project has {settings.Cpus.Count} real-time CPUs ({ids}); pass cpu. Nothing was changed.";
        return null;
    }

    private static List<double> AllowedMs() =>
        RealtimeSettingsXml.AllowedBaseTimes100ns.Select(t => t / PlcTaskCoordinator.TicksPerMs).ToList();
}
