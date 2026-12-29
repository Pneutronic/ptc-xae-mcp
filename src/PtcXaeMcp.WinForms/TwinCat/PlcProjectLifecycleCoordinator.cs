namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// plc-project-lifecycle: create, take in, export and import PLC projects under TIPC, archive the
/// solution and open an archive. Every argument and collision
/// check runs before the XAE is touched — a failing CreateChild raises a MODAL dialog in the XAE
/// (live 2026-10-07). Every mutation is proven by a read-back (TIPC children, or the written file).
/// </summary>
internal sealed class PlcProjectLifecycleCoordinator(ITwinCatSession session)
{
    /// <summary>Where Beckhoff templates are looked up by name. Replaceable for tests.</summary>
    public IReadOnlyList<string> TemplateRoots { get; init; } = PlcProjectLifecycleArgs.DefaultTemplateRoots();

    /// <summary>File timestamps have ~2 s resolution on some file systems.</summary>
    private static readonly TimeSpan TimestampSlack = TimeSpan.FromSeconds(2);

    // ---- twincat_plc_project_create ------------------------------------------------

    public string CreateProject(string name, string? template)
    {
        string? templateError = PlcProjectLifecycleArgs.ResolveTemplate(template, TemplateRoots, out string source);
        var error = RequireRoomForPlcProject()
            ?? Err(PlcProjectLifecycleArgs.ValidateProjectName(name))
            ?? Err(templateError);
        if (error is not null) return error;

        if (!TryListNames(out var before, out error)) return error!;
        error = Err(PlcProjectLifecycleArgs.CheckNameFree(name, before))
            ?? SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        var newFolders = ProjectFolderCandidates(name).Where(d => !Directory.Exists(d)).ToList();
        if (!TryCreate(name, 0, source, vInfoNull: false, out string created, out error))
        {
            // 4024 test 2026-12-04: a failed CreateChild ("Cannot insert project") left the copied template files in
            // <project dir>\<name>, which the .tsproj does not reference. They are removed only when TIPC does not list
            // the project afterwards: on 4026 (live 2026-12-04) CreateChild threw "Project file … already exist" although
            // the project was created — its folder holds that project's sources and must stay.
            string removed;
            if (!TryListNames(out var after, out _))
                removed = " TIPC could not be read after the failure, so nothing was removed." + DescribeLeftover(newFolders, name);
            else if (after.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) >
                     before.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                removed = $" TIPC lists '{name}' now (TIPC: {Join(after)}): the project was created despite the error; nothing was removed. " +
                          "Check it with twincat_plc_list and save with twincat_save_project.";
            else
                removed = RemoveLeftoverFolders(newFolders, name);
            string hint = Path.IsPathFullyQualified(source)
                ? " A .plcproj path as template failed this way on TwinCAT 3.1.4024.22; pass the template by name instead " +
                  $"({string.Join(", ", PlcProjectLifecycleArgs.AvailableTemplateNames(TemplateRoots).DefaultIfEmpty(PlcProjectLifecycleArgs.StandardTemplate))})."
                : "";
            return $"{error}{removed}{hint}";
        }
        return ReadBackNewProject(name, before, created,
            $"Created PLC project '{name}' from template '{source}'.");
    }

    // ---- twincat_plc_project_add_existing ------------------------------------------

    public string AddExisting(string path, string mode, string? name)
    {
        string? modeError = PlcProjectLifecycleArgs.ParseMode(mode, out var parsed);
        var error = RequireRoomForPlcProject()
            ?? Err(PlcProjectLifecycleArgs.RequireExistingFile(path, "path", ".plcproj", ".tpzip"))
            ?? Err(modeError);
        if (error is not null) return error;

        if (string.Equals(Path.GetExtension(path), ".tpzip", StringComparison.OrdinalIgnoreCase))
        {
            // A .tpzip is always unpacked as a copy; MOVE/IN_PLACE have no meaning for an archive.
            if (parsed != PlcProjectAddMode.Copy)
                return $"[Error] mode {mode.Trim().ToUpperInvariant()} does not apply to a .tpzip archive — use mode=COPY (or twincat_plc_project_import).";
            if (string.IsNullOrWhiteSpace(name))
                return "[Error] name is required when path is a .tpzip archive.";
            return Import(path, name);
        }

        // CreateChild ignores the name for a .plcproj and keeps the project's own <Name> (live 2026-10-07).
        string effective = PlcProjectLifecycleArgs.EffectivePlcprojName(path);
        if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name.Trim(), effective, StringComparison.OrdinalIgnoreCase))
            return $"[Error] The XAE names a project taken in from a .plcproj after the project itself ('{effective}'); " +
                   $"it cannot be renamed to '{name}' here. Omit name or pass name='{effective}'.";
        error = Err(PlcProjectLifecycleArgs.ValidateProjectName(effective, "the project's name"));
        if (error is not null) return error;

        if (parsed != PlcProjectAddMode.InPlace)
        {
            // COPY/MOVE put the project folder next to the solution, named after the .plcproj file.
            string? slnDir = SolutionDirectory();
            string target = slnDir is null ? string.Empty : Path.Combine(slnDir, Path.GetFileNameWithoutExtension(path));
            string sourceDir = Path.GetDirectoryName(path) ?? string.Empty;
            if (target.Length > 0 && Directory.Exists(target) && !SamePath(target, sourceDir) && Directory.EnumerateFileSystemEntries(target).Any())
                return $"[Error] mode {parsed.ToString().ToUpperInvariant()} would copy the project to '{target}', which already exists and is not empty. Use mode=IN_PLACE or move it away first.";
        }

        if (!TryListNames(out var before, out error)) return error!;
        error = Err(PlcProjectLifecycleArgs.CheckNameFree(effective, before))
            ?? SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        // Infosys: IN_PLACE passes an empty name.
        string passName = parsed == PlcProjectAddMode.InPlace ? string.Empty : effective;
        // COPY/MOVE put a folder named after the file or the project next to the solution.
        var newFolders = parsed == PlcProjectAddMode.InPlace ? [] : ProjectFolderCandidates(Path.GetFileNameWithoutExtension(path))
            .Concat(ProjectFolderCandidates(effective)).Distinct(StringComparer.OrdinalIgnoreCase).Where(d => !Directory.Exists(d)).ToList();
        if (!TryCreate(passName, (int)parsed, path, vInfoNull: false, out string created, out error))
            return error + (parsed == PlcProjectAddMode.InPlace ? "" : DescribeFailedTakeIn(effective, before, newFolders,
                movedFrom: parsed == PlcProjectAddMode.Move ? path : null));

        string modeText = parsed switch
        {
            PlcProjectAddMode.Copy => "copied into the solution (source unchanged)",
            PlcProjectAddMode.Move => File.Exists(path)
                ? "moved into the solution (note: the source file still exists)"
                : "moved into the solution (source folder moved)",
            _ => $"referenced in place at {path}",
        };
        return ReadBackNewProject(effective, before, created, $"Added PLC project '{effective}' — {modeText}.");
    }

    // ---- twincat_plc_project_export ------------------------------------------------

    public string Export(string plcProjectName, string tpzipPath)
    {
        var error = SessionGuards.RequireOpenSolution(session)
            ?? Err(PlcProjectLifecycleArgs.ValidateProjectName(plcProjectName, "plcProjectName"))
            ?? Err(PlcProjectLifecycleArgs.RequireOutputFile(tpzipPath, "tpzipPath", ".tpzip"));
        if (error is not null) return error;

        if (!TryListNames(out var names, out error)) return error!;
        if (!names.Any(n => string.Equals(n, plcProjectName, StringComparison.OrdinalIgnoreCase)))
            return $"[Error] No PLC project '{plcProjectName}' under TIPC. Present: {Join(names)}.";

        DateTime started = DateTime.UtcNow - TimestampSlack;
        try { session.ExportPlcProject(plcProjectName, tpzipPath); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }

        return FileWrittenSince(tpzipPath, started, "Export")
            ?? $"Exported PLC project '{plcProjectName}' to {tpzipPath}. read-back: {FileProof(tpzipPath)}.";
    }

    // ---- twincat_plc_project_import ------------------------------------------------

    public string Import(string tpzipPath, string name)
    {
        var error = RequireRoomForPlcProject()
            ?? Err(PlcProjectLifecycleArgs.RequireExistingFile(tpzipPath, "tpzipPath", ".tpzip"))
            ?? Err(PlcProjectLifecycleArgs.ValidateProjectName(name));
        if (error is not null) return error;

        if (!TryListNames(out var before, out error)) return error!;
        error = Err(PlcProjectLifecycleArgs.CheckNameFree(name, before))
            ?? SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        // Infosys: TIPC.CreateChild(name, 0, null, pfad) — the name IS honoured for a .tpzip (live 2026-10-07).
        var newFolders = ProjectFolderCandidates(name).Where(d => !Directory.Exists(d)).ToList();
        if (!TryCreate(name, 0, tpzipPath, vInfoNull: true, out string created, out error))
            return error + DescribeFailedTakeIn(name, before, newFolders, movedFrom: null);
        return ReadBackNewProject(name, before, created, $"Imported '{tpzipPath}' as PLC project '{name}'.");
    }

    // ---- twincat_solution_save_archive ---------------------------------------------

    public string SaveArchive(string tszipPath)
    {
        var error = SessionGuards.RequireOpenSolution(session)
            ?? Err(PlcProjectLifecycleArgs.RequireOutputFile(tszipPath, "tszipPath", ".tszip"));
        if (error is not null) return error;

        DateTime started = DateTime.UtcNow - TimestampSlack;
        try
        {
            // The archive is built from the files on disk — save first so it holds the current state.
            session.SaveAll();
            session.SaveSolutionArchive(tszipPath);
        }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }

        return FileWrittenSince(tszipPath, started, "Save as archive")
            ?? $"Saved the solution as archive {tszipPath}. read-back: {FileProof(tszipPath)}.";
    }

    // ---- twincat_solution_open_archive ---------------------------------------------

    public string OpenArchive(string tszipPath, string destDir, string name, bool closeCurrentFirst)
    {
        var error = Err(PlcProjectLifecycleArgs.RequireExistingFile(tszipPath, "tszipPath", ".tszip"))
            ?? Err(PlcProjectLifecycleArgs.ValidateProjectName(name));
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(destDir) || !Path.IsPathFullyQualified(destDir))
            return $"[Error] destDir must be an absolute path: {destDir}";
        if (Directory.Exists(destDir) && Directory.EnumerateFileSystemEntries(destDir).Any())
            return $"[Error] destDir '{destDir}' already exists and is not empty — pass a new or empty directory.";
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(destDir));
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            return $"[Error] The parent directory of destDir does not exist: {parent}";

        try
        {
            var multi = session.MultiXaeBlockReason();
            if (multi is not null) return multi;
            if (!session.IsConnected)
                return McpErrors.EnsureError(session.DescribeUnreachable()) +
                       " Start the XAE first (e.g. twincat_open_project), then retry.";
            if (session.HasOpenSolution())
            {
                if (!closeCurrentFirst)
                    return "[Error] A solution is already open. Use closeCurrentFirst=true (closes it without saving) or close it first.";
                session.CloseSolution(saveFirst: false);
            }
        }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }

        string opened;
        try { opened = session.OpenSolutionArchive(tszipPath, destDir, name); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }

        string expected = Path.Combine(destDir, name + ".sln");
        if (!File.Exists(expected))
            return $"[Error] Open archive did not land: '{expected}' does not exist after AddFromTemplate returned (open solution: '{opened}').";
        string? active;
        try { active = session.ActiveSolutionPath(); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        if (!SamePath(active, expected))
            return $"[Error] The archive was unpacked to '{expected}', but the open solution is '{active ?? "<none>"}'. Open it with twincat_open_project.";
        return $"Opened archive {tszipPath} as {expected}. read-back: the open solution is {active}.";
    }

    // ---- twincat_plc_instance_from_tmc ---------------------------------------------

    public string InstanceFromTmc(string? name, string tmcPath)
    {
        var error = RequireRoomForPlcProject()
            ?? Err(PlcProjectLifecycleArgs.RequireExistingFile(tmcPath, "tmcPath", ".tmc"));
        if (error is not null) return error;

        // CreateChild ignores the name for a .tmc: the instance is named after the TMC module (live 2026-10-07).
        string? module = PlcProjectLifecycleArgs.TmcModuleName(tmcPath);
        if (module is null)
            return $"[Error] '{tmcPath}' contains no <Module> with a <Name> — not a PLC module class file.";
        if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name.Trim(), module, StringComparison.OrdinalIgnoreCase))
            return $"[Error] The XAE names a PLC instance created from a .tmc after its module ('{module}'); " +
                   $"it cannot be named '{name}' here. Omit name or pass name='{module}'.";

        if (!TryListNames(out var before, out error)) return error!;
        error = Err(PlcProjectLifecycleArgs.CheckNameFree(module, before))
            ?? SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        if (!TryCreate(module, 0, tmcPath, vInfoNull: false, out string created, out error)) return error!;
        return ReadBackNewProject(module, before, created, $"Created PLC instance '{module}' from {tmcPath}.",
            next: "link its I/O and activate the configuration (an instance from a .tmc has no PLC source to build)");
    }

    // ---- twincat_plc_project_remove ------------------------------------------------

    /// <summary>
    /// The XAE's "Remove" on a PLC project (issue #160): <c>TIPC.DeleteChild</c>. Live (2026-12-22, 4026.22) it shows no
    /// dialog and leaves the project folder on disk; the project's own instance file (_Config\PLC\&lt;name&gt;.xti,
    /// "Save in own file") is deleted by the XAE itself.
    /// </summary>
    public string Remove(string plcProjectName)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(plcProjectName)) return "[Error] plcProjectName is required.";

        if (!TryListNames(out var before, out error)) return error!;
        var matches = before.Where(n => string.Equals(n, plcProjectName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            return $"[Error] No PLC project '{plcProjectName}' under TIPC. Present: {Join(before)}. Nothing was changed.";
        if (matches.Count > 1)
            return $"[Error] TIPC lists '{matches[0]}' {matches.Count} times — which one is meant cannot be told apart. Remove it by hand in the XAE. Nothing was changed.";
        string name = matches[0];

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        string? plcproj = ReadProjectXml(name) is { } xml ? PlcInstanceSettingsXml.ParseProjectPath(xml) : null;
        bool existed = plcproj is not null && File.Exists(plcproj);
        // The files stay, so they must hold what the editors hold.
        try { session.SaveAll(); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)) + $" '{name}' was not removed."; }
        var ownFiles = OwnInstanceFiles(name);

        string? deleteError = null;
        try { session.DeleteTreeChild("TIPC", name); }
        catch (Exception ex) { deleteError = ComCall.Describe(ex); }

        if (!TryListNames(out var after, out error))
            return $"{error} (after removing '{name}'; check the PLC node in the XAE, the solution was not saved)";
        if (after.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            return deleteError is not null
                ? McpErrors.EnsureError(deleteError) + $" TIPC still lists '{name}'."
                : $"[Error] DeleteChild returned, but TIPC still lists '{name}'. TIPC: {Join(after)}.";

        string save;
        try { session.SaveAll(); save = "saved"; }
        catch (Exception ex) { save = $"[Warn] save failed: {ComCall.Describe(ex)} — call twincat_save_project"; }

        var lines = new List<string>
        {
            $"Removed PLC project '{name}' from the solution. read-back: TIPC lists {Join(after)}; {save}.",
        };
        if (plcproj is null)
            lines.Add("The tree named no .plcproj for it (e.g. an instance created from a .tmc).");
        else if (File.Exists(plcproj))
            lines.Add($"Its files stay on disk: {plcproj}. Add it again with twincat_plc_project_add_existing mode=IN_PLACE.");
        else
            lines.Add(existed
                ? $"[Warn] {plcproj} is no longer on disk after the removal."
                : $"[Warn] {plcproj} was not on disk before the removal either.");
        var deleted = ownFiles.Where(f => !File.Exists(f)).ToList();
        var left = ownFiles.Where(File.Exists).ToList();
        if (deleted.Count > 0) lines.Add($"The XAE deleted its instance file: {string.Join(", ", deleted)}.");
        if (left.Count > 0) lines.Add($"Its instance file is still there: {string.Join(", ", left)}.");
        lines.Add("Its instance settings in the solution (AMS port, variable links, task assignment, init values) are gone with it; adding the project again does not bring them back.");
        return string.Join(Environment.NewLine, lines);
    }

    // ---- helpers ---------------------------------------------------------------------

    private string? ReadProjectXml(string name)
    {
        try { return session.ProduceTreeItemXml($"TIPC^{name}"); }
        catch (Exception) { return null; } // only feeds the result text
    }

    /// <summary>" AMS port 851 …" of a project that was just added, empty when it cannot be read.</summary>
    private string DescribePort(string name)
    {
        try
        {
            return ReadProjectXml(name) is { } xml && PlcInstanceSettingsXml.ParseAdsPort(xml) is int port
                ? $" AMS port {port}, assigned by the XAE (a port from another solution is not taken over; change it with twincat_plc_ams_port)."
                : string.Empty;
        }
        catch (InvalidOperationException) { return string.Empty; }
    }

    /// <summary>The project's independent file (_Config\PLC\&lt;name&gt;.xti) in the solution's directories and their direct subfolders.</summary>
    private IReadOnlyList<string> OwnInstanceFiles(string name) =>
        ProjectFolderCandidates(name).Select(d => Path.Combine(Path.GetDirectoryName(d)!, "_Config", "PLC", name + ".xti"))
            .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private string? RequireRoomForPlcProject() =>
        SessionGuards.RequireOpenSolution(session) ?? SessionGuards.RefuseStandalonePlcSolution(session);

    private static string? Err(string? reason) => reason is null ? null : $"[Error] {reason}";

    private bool TryListNames(out IReadOnlyList<string> names, out string? error)
    {
        try { names = session.ListPlcProjectNames(); error = null; return true; }
        catch (Exception ex) { names = []; error = McpErrors.EnsureError(ComCall.Describe(ex)); return false; }
    }

    private bool TryCreate(string name, int subType, string source, bool vInfoNull, out string created, out string? error)
    {
        try { created = session.CreatePlcProjectChild(name, subType, source, vInfoNull); error = null; return true; }
        catch (Exception ex) { created = string.Empty; error = McpErrors.EnsureError(ComCall.Describe(ex)); return false; }
    }

    /// <summary>Re-reads TIPC (independent of the COM object CreateChild returned) and saves.</summary>
    private string ReadBackNewProject(string expected, IReadOnlyList<string> before, string created, string message,
        string next = "twincat_build_plc to compile it")
    {
        if (!TryListNames(out var after, out var error))
            return $"{error} (after: {message})";
        int countBefore = before.Count(n => string.Equals(n, expected, StringComparison.OrdinalIgnoreCase));
        int countAfter = after.Count(n => string.Equals(n, expected, StringComparison.OrdinalIgnoreCase));
        if (countAfter <= countBefore)
            return $"[Error] CreateChild returned '{created}', but TIPC does not list a new '{expected}'. TIPC: {Join(after)}.";

        string save;
        try { session.SaveAll(); save = "saved"; }
        catch (Exception ex) { save = $"save failed: {ComCall.Describe(ex)} — call twincat_save_project"; }

        return $"{message} read-back: TIPC lists {Join(after)}; {save}.{DescribePort(expected)} Next: {next}.";
    }

    private static string? FileWrittenSince(string path, DateTime startedUtc, string operation)
    {
        if (!File.Exists(path))
            return $"[Error] {operation} did not land: '{path}' does not exist after the call returned.";
        DateTime written = File.GetLastWriteTimeUtc(path);
        return written < startedUtc
            ? $"[Error] {operation} did not land: '{path}' was last written {written:yyyy-MM-dd HH:mm:ss}Z, before this call — it is an old file."
            : null;
    }

    private static string FileProof(string path) =>
        $"{new FileInfo(path).Length} bytes written {File.GetLastWriteTimeUtc(path):HH:mm:ss}Z";

    /// <summary>Where the XAE puts a new PLC project's folder: &lt;dir&gt;\&lt;name&gt; for the solution's content
    /// directories (the .tsproj's directory for a generated .sln) and their direct subfolders.</summary>
    private IReadOnlyList<string> ProjectFolderCandidates(string name)
    {
        var result = new List<string>();
        try
        {
            string? sln = session.ActiveSolutionPath();
            if (string.IsNullOrEmpty(sln)) return result;
            foreach (string dir in SolutionFile.ContentDirectories(sln).Where(Directory.Exists))
            {
                result.Add(Path.Combine(dir, name));
                foreach (string sub in Directory.EnumerateDirectories(dir)) result.Add(Path.Combine(sub, name));
            }
        }
        // Only feeds the clean-up after a failed create; the XAE call itself reports real failures.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // A failed add_existing/import. Nothing is removed: after a MOVE the new folder may hold the only copy.
    private string DescribeFailedTakeIn(string name, IReadOnlyList<string> before, IReadOnlyList<string> newFolders, string? movedFrom)
    {
        bool read = TryListNames(out var after, out _);
        if (read && after.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) >
                    before.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            return $" TIPC lists '{name}' now: the project was added despite the error. Check it with twincat_plc_list and save with twincat_save_project.";

        var present = newFolders.Where(Directory.Exists).ToList();
        string unread = read ? "" : " TIPC could not be read after the failure.";
        if (movedFrom is null)
            return present.Count == 0 && read ? "" : unread + DescribeLeftover(newFolders, name);

        bool sourceThere = File.Exists(movedFrom);
        if (present.Count == 0 && sourceThere && read) return "";
        string where = present.Count > 0 ? string.Join(", ", present) : $"a new folder next to the solution";
        string source = sourceThere ? $"{movedFrom} is still there" : $"{movedFrom} is no longer there";
        return $"{unread} The failed MOVE may have left files in {where} ({source}). They may be the only copy: keep them until you have checked.";
    }

    private static string DescribeLeftover(IReadOnlyList<string> newFolders, string name)
    {
        var present = newFolders.Where(Directory.Exists).ToList();
        return present.Count == 0
            ? $" Check for a new folder '{name}' next to the solution."
            : $" The failed call may have left this behind: {string.Join(", ", present)}. Check it and remove it by hand if no project uses it.";
    }

    private static string RemoveLeftoverFolders(IReadOnlyList<string> newFolders, string name)
    {
        var removed = new List<string>();
        var kept = new List<string>();
        foreach (string dir in newFolders.Where(d => File.Exists(Path.Combine(d, name + ".plcproj"))))
        {
            try { Directory.Delete(dir, recursive: true); removed.Add(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept.Add($"{dir} ({ex.Message})"); }
        }
        string text = removed.Count == 0 ? "" : $" The folder the failed call left behind was removed: {string.Join(", ", removed)}.";
        if (kept.Count > 0) text += $" Left behind, remove by hand: {string.Join(", ", kept)}.";
        return text;
    }

    private string? SolutionDirectory()
    {
        try
        {
            string? sln = session.ActiveSolutionPath();
            return string.IsNullOrEmpty(sln) ? null : Path.GetDirectoryName(sln);
        }
        catch (Exception) { return null; } // only feeds an optional pre-check; the XAE call reports real failures
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static string Join(IReadOnlyList<string> names) => names.Count == 0 ? "<none>" : string.Join(", ", names);
}
