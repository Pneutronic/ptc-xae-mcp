using System.Text.RegularExpressions;
using System.Xml;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// After a successful build: a PLC that declares AT %I*/%Q* variables needs process-image nodes below its instance to be
/// linked. A new PLC project can lack them until its task contexts are read again; this says so. Read-only, never throws.
/// </summary>
internal static class PlcProcessImageCheck
{
    // Comments, pragmas and strings, which may mention an address without declaring one.
    private static readonly Regex NotCode = new(@"//[^\n]*|\(\*.*?\*\)|\{[^}]*\}|'(\$.|[^'$])*'|""(\$.|[^""$])*""",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ProcessImageAddress = new(@"\bAT\s+%[IQ]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static bool DeclaresProcessImage(string declaration) =>
        ProcessImageAddress.IsMatch(NotCode.Replace(declaration, " "));

    /// <summary><paramref name="summary"/> of a build, with the [Warn] lines of the check when the build succeeded.</summary>
    public static string Append(ITwinCatSession session, string summary, bool success, string? plcProjectName)
    {
        if (!success) return summary;
        var lines = Check(session, plcProjectName);
        return lines.Count == 0 ? summary : summary + "\n" + string.Join("\n", lines);
    }

    private static List<string> Check(ITwinCatSession session, string? plcProjectName)
    {
        var lines = new List<string>();
        try
        {
            string? solution = session.ActiveSolutionPath();
            if (string.IsNullOrEmpty(solution) || !File.Exists(solution)) return lines;

            var projects = PlcSourceFiles.FindPlcProjects(solution)
                .Where(p => plcProjectName is null
                            || string.Equals(p.PlcName, plcProjectName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(Path.GetFileNameWithoutExtension(p.PlcprojPath), plcProjectName, StringComparison.OrdinalIgnoreCase))
                .Where(Declares)
                .ToList();
            if (projects.Count == 0) return lines;

            var instances = PlcContextRefresher.ListInstances(session);
            foreach (var project in projects)
            {
                foreach (string instance in instances.Where(i => string.Equals(i.Split('^')[1], project.PlcName, StringComparison.OrdinalIgnoreCase)))
                {
                    if (session.ListAllTreeChildren(instance).Any(c => Schema.LinkCandidates.IsImageFolderName(c.Name))) continue;
                    lines.Add($"[Warn] PLC '{project.PlcName}' declares AT %I*/%Q* variables, but '{instance}' shows no process-image " +
                              "nodes, so they cannot be linked yet. Call twincat_plc_refresh_contexts.");
                }
            }
        }
        // A busy XAE too: the build is done, its result must neither be lost nor repeated for this check.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lines.Add($"[Note] Process-image check skipped: {ex.Message}");
        }
        return lines;
    }

    private static bool Declares(PlcProjectFile project)
    {
        foreach (string file in PlcSourceFiles.SourceFiles(project.PlcprojPath))
        {
            try
            {
                if (PlcSourceFiles.ParseSections(File.ReadAllText(file))
                    .Any(s => s.Key.EndsWith("decl", StringComparison.Ordinal) && s.Text is not null && DeclaresProcessImage(s.Text)))
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException) { }
        }
        return false;
    }
}
