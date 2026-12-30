using System.Xml;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>Tree paths of PLC objects whose text this server changed in the XAE since the last proof on disk (#179).</summary>
internal sealed class PlcWriteLog
{
    private readonly object _gate = new();
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string treePath) { lock (_gate) _paths.Add(treePath.Trim()); }

    public void Remove(IEnumerable<string> treePaths) { lock (_gate) _paths.ExceptWith(treePaths); }

    public void Clear() { lock (_gate) _paths.Clear(); }

    public IReadOnlyList<string> Snapshot() { lock (_gate) return _paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }
}

/// <summary>What the comparison after a save found; both null when no PLC object was written.</summary>
internal sealed record PlcWriteCheckResult(string? Error, string? Note);

/// <summary>
/// After a save: compares the source file of every PLC object written since the last proof with the texts the XAE holds.
/// The XAE's dirty flags do not cover such a write (no editor tab is open), so only the content decides (#179).
/// </summary>
internal static class PlcWriteCheck
{
    private sealed record SourceFile(PlcProjectFile Project, string File, string Relative, string TreePath);

    public static PlcWriteCheckResult Run(ITwinCatSession session)
    {
        var paths = session.PlcWrites.Snapshot();
        if (paths.Count == 0) return new(null, null);

        var stale = new List<string>();
        var unproven = new List<string>();
        var proven = new List<string>();
        int files = 0;

        List<SourceFile> sources;
        try { sources = SourceFilesOf(session); }
        catch (Exception ex) when (IsExpected(ex))
        {
            return new(null, $"[Warn] Not compared with the files on disk ({ex.Message}): {string.Join(", ", paths)}.");
        }

        var byFile = new Dictionary<string, (SourceFile Source, List<string> Paths)>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            var source = sources.FirstOrDefault(s => (path + "^").StartsWith(s.TreePath + "^", StringComparison.OrdinalIgnoreCase));
            if (source is not null)
            {
                if (!byFile.TryGetValue(source.File, out var entry)) byFile[source.File] = entry = (source, []);
                entry.Paths.Add(path);
            }
            else if (Exists(session, path)) unproven.Add($"{path} (no source file found in the .plcproj)");
            else proven.Add(path); // deleted, renamed or moved since: nothing left to compare under this path
        }

        foreach (var (source, objectPaths) in byFile.Values)
        {
            try
            {
                var onDisk = PlcSourceFiles.ParseSections(File.ReadAllText(source.File));
                var inXae = session.ReadPlcObjectSections(source.Project.PlcName, source.Relative);
                if (!inXae.Any(s => s.Key is "decl" or "impl")) unproven.Add($"{source.File} (the XAE object exposes no text)");
                else if (PlcSourceFiles.Differences(onDisk, inXae) is { Count: > 0 } keys) stale.Add($"{source.File} ({string.Join(", ", keys)})");
                else
                {
                    files++;
                    proven.AddRange(objectPaths);
                }
            }
            catch (FileNotFoundException) { stale.Add($"{source.File} (the file does not exist)"); }
            catch (Exception ex) when (IsExpected(ex)) { unproven.Add($"{source.File} ({ex.Message})"); }
        }
        session.PlcWrites.Remove(proven);

        string? error = stale.Count == 0 ? null :
            "[Error] The save did NOT write PLC changes to disk: " + string.Join("; ", stale) + ". The XAE holds the new text, the " +
            "file the old one. Do not close the project without saving: the change would be lost. Open the object " +
            "(twincat_open_object), save again, or build and compare again.";
        var notes = new List<string>();
        if (files > 0) notes.Add($"PLC objects written by this server: {files} file(s) hold the same text as the XAE.");
        if (unproven.Count > 0) notes.Add("[Warn] Not compared with the files on disk: " + string.Join("; ", unproven) + ".");
        return new(error, notes.Count == 0 ? null : string.Join("\n", notes));
    }

    // The folders below the PLC project node mirror the folders below the .plcproj; the file stem is the object name.
    private static List<SourceFile> SourceFilesOf(ITwinCatSession session)
    {
        string? sln = session.ActiveSolutionPath();
        if (string.IsNullOrEmpty(sln) || !File.Exists(sln)) throw new InvalidOperationException("the solution file is not readable");
        var nodes = session.ListPlcProjects();
        var result = new List<SourceFile>();
        foreach (var project in PlcSourceFiles.FindPlcProjects(sln))
        {
            var node = nodes.FirstOrDefault(n => string.Equals(n.Name, project.PlcName, StringComparison.OrdinalIgnoreCase));
            if (node is null || Path.GetDirectoryName(project.PlcprojPath) is not { } dir) continue;
            foreach (string file in PlcSourceFiles.SourceFiles(project.PlcprojPath))
            {
                string relative = Path.GetRelativePath(dir, file);
                string stem = Path.ChangeExtension(relative, null);
                result.Add(new(project, file, relative, node.Path + "^" + stem.Replace('\\', '^').Replace('/', '^')));
            }
        }
        return result;
    }

    private static bool Exists(ITwinCatSession session, string path)
    {
        try { return session.ProbePlcNode(path).Exists; }
        catch (Exception ex) when (IsExpected(ex)) { return true; }
    }

    private static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException or NotSupportedException;
}
