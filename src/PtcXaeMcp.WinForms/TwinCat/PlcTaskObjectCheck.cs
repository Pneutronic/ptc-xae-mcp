using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The PLC project keeps its own copy of a task's cycle time (µs) and priority in the task object (.TcTTO) of the task
/// reference; changing the real-time task does not necessarily change it, and when the two differ the XAE opens the project
/// with an unlinked task reference. This compares the saved file with the task.
/// Read-only: the file is never written while the XAE has the solution open.
/// </summary>
internal static class PlcTaskObjectCheck
{
    private const string Differs = "still differs from the task";

    /// <summary>True for a line of <see cref="Compare"/> that reports different values (not an unreadable file).</summary>
    public static bool IsDifference(string line) => line.Contains(Differs, StringComparison.Ordinal);

    /// <summary>
    /// One line per task reference: a confirmation when the task object carries the values, "[Warn] ..." with both values
    /// when it differs or cannot be read. A null value is not compared.
    /// </summary>
    public static List<string> Compare(string? solutionPath, IReadOnlyList<PlcTaskLink> references, uint? cycleTime100ns, int? priority)
    {
        var lines = new List<string>();
        if (cycleTime100ns is null && priority is null) return lines;
        if (string.IsNullOrEmpty(solutionPath))
        {
            lines.Add("The PLC task object (.TcTTO) was not compared with the task: the path of the solution is unknown.");
            return lines;
        }
        foreach (var reference in references)
        {
            var (file, task, problem) = Find(solutionPath, reference);
            if (task is null)
            {
                lines.Add($"[Warn] The PLC task object of '{reference.Path}' could not be read ({problem}): whether it carries the " +
                          "new values of the task was not checked. Check it in the XAE before activating.");
                continue;
            }

            var differences = new List<string>();
            var same = new List<string>();
            if (cycleTime100ns is uint ticks)
            {
                string wanted = Number(ticks / 10m);
                string? text = task.Element("CycleTime")?.Value.Trim();
                if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal us))
                    (us * 10m == ticks ? same : differences).Add(
                        us * 10m == ticks ? $"CycleTime {wanted} µs" : $"CycleTime {Number(us)} µs (task: {wanted} µs)");
                else
                    differences.Add($"CycleTime <unreadable> (task: {wanted} µs)");
            }
            // The priority element is optional.
            if (priority is int p && task.Element("Priority") is XElement element)
            {
                if (int.TryParse(element.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int now))
                    (now == p ? same : differences).Add(now == p
                        ? $"priority {p.ToString(CultureInfo.InvariantCulture)}"
                        : $"priority {now.ToString(CultureInfo.InvariantCulture)} (task: {p.ToString(CultureInfo.InvariantCulture)})");
                else
                    differences.Add($"priority <unreadable> (task: {p.ToString(CultureInfo.InvariantCulture)})");
            }

            if (differences.Count > 0)
                lines.Add($"[Warn] The PLC task object of '{reference.Path}' ({file}) {Differs}: " +
                          $"{string.Join("; ", differences)}. At the next open the XAE may drop the link of the task reference, and the " +
                          "PLC then does not build or keeps its old cycle time: set the values in the task object in the XAE before closing, " +
                          "and do not edit the file while the solution is open.");
            else if (same.Count > 0)
                lines.Add($"PLC task object of '{reference.Path}': {string.Join(", ", same)}, as the task (read from the saved file).");
        }
        return lines;
    }

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    // The <Task Name="<reference>"> element among the .TcTTO files of the reference's PLC project.
    private static (string? File, XElement? Task, string? Problem) Find(string solutionPath, PlcTaskLink reference)
    {
        try
        {
            var projects = PlcSourceFiles.FindPlcProjects(solutionPath)
                .Where(p => string.Equals(p.PlcName, reference.PlcName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (projects.Count == 0) return (null, null, $"no PLC project file of '{reference.PlcName}' was found");

            string? unreadable = null;
            foreach (string file in projects.SelectMany(p => PlcSourceFiles.TaskObjectFiles(p.PlcprojPath)))
            {
                XElement? task;
                try { task = XDocument.Load(file).Root?.Element("Task"); }
                catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
                {
                    unreadable = $"{file}: {ex.Message}";
                    continue;
                }
                if (string.Equals((string?)task?.Attribute("Name"), reference.Name, StringComparison.OrdinalIgnoreCase))
                    return (file, task, null);
            }
            return (null, null, unreadable ?? $"no .TcTTO of '{reference.PlcName}' holds a task '{reference.Name}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or XmlException)
        {
            return (null, null, ex.Message);
        }
    }
}
