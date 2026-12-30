using System.Globalization;
using PtcXaeMcp.WinForms.TwinCat.HostSelection;
namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed class LifecycleCoordinator(ITwinCatSession session)
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The missing .xti references of the solution last opened with allowMissingReferences=true; save and
    /// close-with-save repeat them. Process-wide like the XAE's open solution.
    /// </summary>
    internal static FileReferenceMemo? OpenedWithMissingReferences { get; private set; }

    internal sealed record FileReferenceMemo(string SolutionPath, string Description);

    /// <summary>
    /// Issue #81 (twincat_solution_create): a new solution &lt;destDir&gt;\&lt;name&gt;.sln with one empty TwinCAT project
    /// &lt;destDir&gt;\&lt;name&gt;\&lt;name&gt;.tsproj from the installed project template, the way File &gt; New &gt; TwinCAT
    /// Project makes it. Launches the XAE when none runs. Proved by the files on disk and the open solution.
    /// </summary>
    public async Task<string> CreateSolutionAsync(string destDir, string name, bool closeCurrentFirst, CancellationToken ct,
        string host = "auto", Func<string, bool>? fileExists = null, IReadOnlyList<string>? templateCandidates = null)
    {
        fileExists ??= File.Exists;
        if (PlcProjectLifecycleArgs.ValidateProjectName(name) is { } nameError) return $"[Error] {nameError}";
        if (string.IsNullOrWhiteSpace(destDir) || !Path.IsPathFullyQualified(destDir))
            return $"[Error] destDir must be an absolute path: {destDir}";
        if (Directory.Exists(destDir) && Directory.EnumerateFileSystemEntries(destDir).Any())
            return $"[Error] destDir '{destDir}' already exists and is not empty — pass a new or empty directory.";
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(destDir));
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            return $"[Error] The parent directory of destDir does not exist: {parent}";
        if (!XaeHostReport.TryParseOverride(host, out XaeHostClass? hostOverride))
            return $"[Error] host must be auto, 64 or 32 (got '{host}').";
        if (hostOverride is { } forcedClass && HostOverrideError(forcedClass) is { } overrideError)
            return $"[Error] {overrideError}";

        templateCandidates ??= TwinCatProjectTemplate.Candidates();
        string? template = TwinCatProjectTemplate.Find(templateCandidates, fileExists);
        if (template is null)
            return "[Error] The TwinCAT project template was not found (looked for " +
                   string.Join(", ", templateCandidates) + "). Is the TwinCAT XAE installed?";

        if (session.MultiXaeBlockReason() is { } multi) return multi;
        if (!session.IsConnected)
            await session.ConnectOrLaunchAsync(launchWithSlnPath: null, timeout: LaunchTimeout, ct: ct,
                hostOverride: hostOverride ?? NewSolutionHost());
        if (!session.IsConnected)
            return "[Error] Unable to connect to TwinCAT XAE after launch attempt.";
        if (session.HasOpenSolution())
        {
            if (!closeCurrentFirst)
                return "[Error] A solution is already open. Use closeCurrentFirst=true (closes it without saving) or close it first.";
            session.CloseSolution(saveFirst: false);
        }

        // The 4024 XAE does not create destDir itself (AddFromTemplate: DirectoryNotFoundException, live 2026-12-04);
        // 4026 does. Creating it here is the same on both. destDir was new or empty, so all it holds after a failure is ours.
        bool destDirIsOurs = !Directory.Exists(destDir);
        try { Directory.CreateDirectory(destDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"[Error] destDir '{destDir}' could not be created: {ex.Message}";
        }

        string sln = Path.Combine(destDir, name + ".sln");
        string tsproj = Path.Combine(destDir, name, name + ".tsproj");
        string opened;
        try
        {
            opened = session.CreateSolution(destDir, name, template);
            session.SaveAll();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"[Error] The solution could not be created: {ex.Message}. {UndoHalfCreatedSolution(destDir, destDirIsOurs)}";
        }

        var missing = new[] { sln, tsproj }.Where(f => !File.Exists(f)).ToList();
        if (missing.Count > 0)
            return $"[Error] The new solution did not land: {string.Join(" and ", missing)} does not exist after the XAE returned " +
                   $"(open solution: '{opened}'). {UndoHalfCreatedSolution(destDir, destDirIsOurs)}";
        string? active = session.ActiveSolutionPath();
        if (!SolutionPathMatch.Equal(active, sln))
            return $"[Error] The solution was created as '{sln}', but the open solution is '{active ?? "<none>"}'. Open it with twincat_open_project.";
        HostReport? hostReport = HostReportFor(sln, hostOverride);
        string hostWarnings = hostReport is null ? "" : string.Concat(hostReport.Warnings.Select(w => w + "\n"));
        return hostWarnings + $"Created solution {sln} with the empty TwinCAT project {tsproj} (template {template}). " +
               $"read-back: both files exist, the open solution is {active}.{(hostReport is null ? "" : " " + hostReport.Info)}\n" +
               $"{McpErrors.NextPrefix}twincat_plc_project_create adds a PLC project; twincat_set_target sets the target and platform.";
    }

    // A failed create left an unnamed solution open on 4024: get_active_project then took 20 s and a build opened
    // "Save As" (live 2026-12-04). Close it without saving and remove what the attempt wrote into the (formerly empty)
    // destDir, so the same call can simply be repeated.
    private string UndoHalfCreatedSolution(string destDir, bool destDirIsOurs)
    {
        var done = new List<string>();
        try
        {
            if (session.HasOpenSolution())
            {
                session.CloseSolution(saveFirst: false);
                done.Add("the half-created solution was closed without saving");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            done.Add($"closing the half-created solution failed ({ex.Message}) — close it with twincat_close_project(saveFirst=false)");
        }
        try
        {
            if (destDirIsOurs && Directory.Exists(destDir))
            {
                Directory.Delete(destDir, recursive: true);
                done.Add($"'{destDir}' was removed again");
            }
            else if (Directory.Exists(destDir) && Directory.EnumerateFileSystemEntries(destDir).Any())
            {
                foreach (string dir in Directory.EnumerateDirectories(destDir)) Directory.Delete(dir, recursive: true);
                foreach (string file in Directory.EnumerateFiles(destDir)) File.Delete(file);
                done.Add($"'{destDir}' was emptied again");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            done.Add($"'{destDir}' could not be removed ({ex.Message})");
        }
        return done.Count == 0 ? "Nothing was left behind." : char.ToUpperInvariant(done[0][0]) + string.Join("; ", done)[1..] + ".";
    }

    public async Task<string> OpenProjectAsync(
        string slnPath, bool closeCurrentFirst, CancellationToken ct, bool allowMissingReferences = false,
        string host = "auto")
    {
        var argError = OpenProjectArgs.Validate(slnPath);
        if (argError is not null)
            return $"[Error] {argError}";
        if (!XaeHostReport.TryParseOverride(host, out XaeHostClass? hostOverride))
            return $"[Error] host must be auto, 64 or 32 (got '{host}').";
        if (hostOverride is { } forcedClass && HostOverrideError(forcedClass) is { } overrideError)
            return $"[Error] {overrideError}";

        slnPath = SolutionFile.ResolveSolution(slnPath);

        // Before the XAE sees the project: a broken configuration must not be loaded (a later save
        // damages the .tsproj). Unreadable files only warn — the XAE decides about those itself.
        FileReferenceReport references;
        try { references = FileReferencePreflight.Check(slnPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            references = new FileReferenceReport([], [$"file reference check skipped: {ex.Message}"]);
        }
        string? referenceWarn = null;
        if (references.Missing.Count > 0)
        {
            string description = FileReferencePreflight.Describe(references.Missing);
            if (!allowMissingReferences)
                return $"[Error] {description} Opening would load a broken configuration, and saving it damages the .tsproj. " +
                       "Restore the files (e.g. from version control) or pass allowMissingReferences=true.";
            referenceWarn = $"[Warn] Opened with missing references: {description} Do not save before they are restored.";
        }
        if (references.Warnings.Count > 0)
            referenceWarn = (referenceWarn is null ? "" : referenceWarn + "\n") + $"[Warn] {string.Join("; ", references.Warnings)}.";

        if (MissingIntegrationFor(slnPath, hostOverride) is { } integrationError)
            return $"[Error] {integrationError}";

        string result;
        try { result = await OpenCheckedAsync(slnPath, closeCurrentFirst, ct, hostOverride); }
        catch (XaeBlockedException ex) { return OpenBlockedMessage(slnPath, ex); }
        if (McpErrors.IsError(result)) return result;
        OpenedWithMissingReferences = references.Missing.Count > 0
            ? new FileReferenceMemo(slnPath, FileReferencePreflight.Describe(references.Missing))
            : null;

        // Issue #58: after a restart the XAE can come back with another platform than the project was saved
        // with; say which one is active, and warn when it does not fit the target.
        ProjectTargetInfo projectTarget = ReadProjectTargetOrUnknown();
        string? platformNote = null;
        if (PlatformFit.PlatformToRestore(projectTarget) is { } restore)
        {
            string chosen = projectTarget.Platform!;
            string? now = TrySetPlatform(restore);
            if (!Landed(now, restore))
            {
                // Right after a notice the XAE showed while loading (a Safety project from a newer version, #97) it can
                // still be busy; one more attempt after a short pause.
                await Task.Delay(PlatformRetryDelay, ct);
                now = TrySetPlatform(restore);
            }
            if (Landed(now, restore))
            {
                projectTarget = projectTarget with { Platform = now };
                platformNote = $"The XAE opened it with '{chosen}'; the .tsproj is saved for a 64-bit target " +
                               $"(Target64Bit=\"true\"), so the platform was set to '{restore}' (read back).";
            }
            else
            {
                platformNote = $"The XAE opened it with '{chosen}'; setting '{restore}' for the 64-bit project did not land " +
                               $"(reads back '{now ?? "unknown"}', tried twice). Set it with twincat_set_target (platform " +
                               $"'{restore}') or open the project again before building.";
            }
        }
        if (projectTarget.Platform is not null)
        {
            result = $"{result}{(result.EndsWith('.') ? "" : ".")} {projectTarget.Describe()}";
            if (platformNote is not null) result = $"{result} {platformNote}";
            PlatformFitResult fit = PlatformFit.Check(projectTarget);
            if (fit.Kind != PlatformFitKind.Ok)
                referenceWarn = (referenceWarn is null ? "" : referenceWarn + "\n") + $"[Warn] {fit.Message}";
        }

        HostReport? hostReport = HostReportFor(slnPath, hostOverride);
        if (hostReport is not null)
        {
            result = $"{result}{(result.EndsWith('.') ? "" : ".")} {hostReport.Info}";
            if (hostReport.Warnings.Count > 0)
                referenceWarn = (referenceWarn is null ? "" : referenceWarn + "\n") + string.Join("\n", hostReport.Warnings);
        }
        return referenceWarn is null ? result : $"{referenceWarn}\n{result}";
    }

    // #110: dialogs while loading (on 4024 one Safety notice per .splcproj of a newer version) can hold the open past
    // the wait. The XAE goes on loading once they are answered, but nothing after the load ran: no platform switch for
    // a 64-bit project, no stale baseline. Say what is left to do instead of a bare "blocked".
    private static string OpenBlockedMessage(string slnPath, XaeBlockedException ex)
    {
        bool? target64Bit = null;
        try { target64Bit = SolutionFile.TsprojOf(slnPath) is { } tsproj ? SolutionFile.ReadTarget64Bit(tsproj) : null; }
        catch (Exception readEx) when (readEx is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }

        string dialog = ex.Dialog is null ? "" : $" '{ex.Dialog}'";
        string platform = target64Bit == true
            ? $" The platform was not checked: the project is saved for a 64-bit target (Target64Bit=\"true\"), and the XAE " +
              $"may load it as '{SolutionFile.RtX86}'. Set '{SolutionFile.RtX64}' with twincat_set_target, or open the " +
              "project again with closeCurrentFirst=true once no dialog is left."
            : "";
        return $"[Error] Opening {slnPath} is held by an XAE dialog{dialog} ({ex.Message}) " +
               "The XAE goes on loading once it is answered: list it with twincat_xae_dialogs, answer it with " +
               "twincat_xae_dialog_answer (several may follow), then check with twincat_get_active_project." + platform;
    }

    /// <summary>Pause before the second attempt to set the platform after an open; tests set it to zero.</summary>
    internal TimeSpan PlatformRetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    private static bool Landed(string? now, string platform) =>
        now is not null && string.Equals(now.Trim(), platform, StringComparison.OrdinalIgnoreCase);

    // Best effort: the platform note must never turn a successful open into a failure (an HMI-only solution has no
    // System Manager to ask).
    // Best effort like the read: a platform the XAE refuses leaves the warning of PlatformFit.Check in place.
    private string? TrySetPlatform(string platform)
    {
        try { return session.SetActivePlatform(platform); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private ProjectTargetInfo ReadProjectTargetOrUnknown()
    {
        try { return session.ReadProjectTarget(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            return ProjectTargetInfo.Unknown;
        }
    }

    /// <summary>Resolves the TcVersion → XAE host mapping; tests pass their own resolver and probes.</summary>
    internal XaeHostResolver HostResolver { get; init; } = new();
    internal Func<string, bool> ExeExists { get; init; } = File.Exists;
    internal Func<IReadOnlyList<string>> RunningHosts { get; init; } = XaeHostReport.RunningHosts;
    internal Func<string, bool?> ShellHasTwinCat { get; init; } = XaeShellIntegration.HasTwinCatProjectType;

    // Before the XAE is started or asked: the shell that will open the solution must know the TwinCAT project
    // types, otherwise the XAE stops at a modal and opens no System Manager. Only the shell the open will really use
    // is checked: the override, or the TcVersion's choice unless an XAE of the other bitness is already running
    // (auto then attaches to that one). Never fails the open on its own errors.
    private string? MissingIntegrationFor(string slnPath, XaeHostClass? hostOverride)
    {
        try
        {
            XaeHostSelection? host;
            if (hostOverride is { } forced)
                host = HostResolver.Resolve(forced);
            else
            {
                string? tsproj = TsprojLocator.FindForSolution(slnPath);
                if (tsproj is null || !HostResolver.TryResolveFromTsprojFile(tsproj, out host, out _) || host is null)
                    return null;
                IReadOnlyList<string> running = RunningHosts();
                if (running.Count > 0 && !running.Contains(host.ProgId, StringComparer.OrdinalIgnoreCase))
                    return null;
            }
            return XaeHostReport.MissingIntegrationError(host, hostOverride is not null, HostResolver, ExeExists, ShellHasTwinCat);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // Best effort: the host note must never turn a successful open into a failure.
    private HostReport? HostReportFor(string slnPath, XaeHostClass? hostOverride)
    {
        try { return XaeHostReport.ForSolution(slnPath, HostResolver, ExeExists, RunningHosts, hostOverride); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // A new solution has no TcVersion to select the host from, and the plain launch can start the 32-bit XAE next to an
    // installed 64-bit one (live 2026-12-29); the project it then creates carries a TcVersion that selects the 64-bit
    // one. So the 64-bit XAE is started when it is installed with TwinCAT; null leaves the launch as it was.
    private XaeHostClass? NewSolutionHost()
    {
        if (RunningHosts().Count > 0) return null;
        XaeHostSelection shell64 = HostResolver.Resolve(XaeHostClass.Shell64);
        return ExeExists(shell64.ExePath) && ShellHasTwinCat(shell64.ExePath) != false ? XaeHostClass.Shell64 : null;
    }

    // An override never starts a second XAE and never attaches to the other bitness: the requested
    // host must be installed, and a running XAE of the other bitness has to be closed first.
    private string? HostOverrideError(XaeHostClass hostClass)
    {
        XaeHostSelection wanted = HostResolver.Resolve(hostClass);
        string name = XaeHostReport.Name(wanted.ProgId);
        if (!ExeExists(wanted.ExePath))
            return $"host={XaeHostReport.ShortName(hostClass)} was requested, but the {name} is not installed (expected {wanted.ExePath}).";

        IReadOnlyList<string> running = RunningHosts();
        if (running.Count > 0 && !running.Contains(wanted.ProgId, StringComparer.OrdinalIgnoreCase))
            return $"host={XaeHostReport.ShortName(hostClass)} was requested, but the running XAE is " +
                   $"{string.Join(" and ", running.Select(XaeHostReport.Name))}. Close it first " +
                   "(twincat_close_project, then end the XAE); the MCP never runs two XAEs.";
        return null;
    }

    private async Task<string> OpenCheckedAsync(string slnPath, bool closeCurrentFirst, CancellationToken ct,
        XaeHostClass? hostOverride)
    {

        await session.ConnectOrLaunchAsync(
            launchWithSlnPath: session.IsConnected ? null : slnPath,
            timeout: LaunchTimeout,
            ct: ct,
            hostOverride: hostOverride);

        if (!session.IsConnected)
            return "[Error] Unable to connect to TwinCAT XAE after launch attempt.";

        // SolutionPathMatch, not a text compare: a launch with an 8.3 path (C:\Users\SOMEUS~1\…) comes back from the
        // XAE as the long path, and the open used to answer "A solution is already open" for its own solution.
        bool launchedWithSln = session.HasOpenSolution()
            && SolutionPathMatch.Equal(session.ActiveSolutionPath(), slnPath);

        if (!launchedWithSln)
        {
            if (session.HasOpenSolution())
            {
                if (!closeCurrentFirst)
                    return "[Error] A solution is already open. Use closeCurrentFirst=true or close it manually.";
                session.CloseSolution(saveFirst: false);
            }

            session.OpenSolution(slnPath);
        }

        // hmi-views: an HMI-only solution has no System Manager to wait for.
        if (SolutionFile.IsHmiOnly(slnPath))
            return $"Opened {slnPath}. HMI-only solution (no TwinCAT project)." + HmiNote();

        // The solution's Projects collection can be momentarily empty right
        // after Open() while XAE finishes loading (same settle lag as the
        // system-manager poll in TwinCatComSession). Retry Probe() until the
        // system manager is visible or the deadline passes.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(120);
        while (true)
        {
            try
            {
                var status = session.Probe();
                EstablishStaleBaseline();
                return $"Opened {slnPath}. Active project: {status.ProjectName}";
            }
            catch (InvalidOperationException) when (DateTime.UtcNow < deadline)
            {
                // A modal XAE dialog (TE2000 project migration, engineering-server license)
                // blocks the load; say so instead of waiting out the deadline silently.
                if (session.FindHmiBlockingDialog() is { } dialog)
                    return $"[Error] Opened {slnPath}, but the XAE shows a modal dialog: '{dialog}'. " +
                           "Answer it in the XAE (the MCP never does), then check with twincat_get_active_project.";
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    /// <summary>The disk-vs-XAE baseline the builds compare against; tests pass their own instance.</summary>
    internal StaleBufferGuard StaleGuard { get; init; } = StaleBufferGuard.Shared;

    // The XAE just loaded every PLC file from disk: this is the point where disk and XAE agree.
    // Best effort — a baseline that cannot be recorded is recorded by the first build instead.
    private void EstablishStaleBaseline()
    {
        StaleGuard.Reset();
        session.PlcWrites.Clear();
        try { StaleGuard.Establish(session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
    }

    private string HmiNote()
    {
        try
        {
            if (session.FindHmiBlockingDialog() is { } dialog)
                return $" The XAE shows a modal dialog: '{dialog}' — answer it in the XAE (the MCP never does).";
            var list = session.ListHmiProjects();
            return list.Projects.Count == 0
                ? " No HMI project loaded yet — check with twincat_hmi_list_projects."
                : " HMI projects: " + string.Join(", ", list.Projects.Select(p => p.IsReady ? p.Name : p.Name + " (loading)")) + ".";
        }
        catch (Exception ex) when (HmiCoordinator.IsHmiFailure(ex))
        {
            return " HMI projects not readable yet — check with twincat_hmi_list_projects.";
        }
    }

    public string SaveProject()
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        string? referenceWarn = MissingReferencesWarn();
        var r = ConfirmUnchangedByContent(session.SaveProjectVerified());
        var written = PlcWriteCheck.Run(session);

        var sb = new System.Text.StringBuilder();
        if (written.Error is not null) sb.AppendLine(written.Error);
        if (referenceWarn is not null) sb.AppendLine(referenceWarn);
        sb.AppendLine(r.Message);
        if (written.Note is not null) sb.AppendLine(written.Note);
        foreach (var d in r.Documents)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  {(d.Flushed ? "ok " : d.AlreadyOnDisk ? "ok (already on disk)" : "NOT FLUSHED")} {d.Path}");
        return sb.ToString().TrimEnd();
    }

    // #94: a document the XAE reports saved whose file was not rewritten — after twincat_plc_rename, which writes the
    // POU and its callers itself. Such a file counts as saved only when its declaration and implementation equal what
    // the XAE holds; an unreadable or differing file stays NOT FLUSHED.
    private SaveProjectResult ConfirmUnchangedByContent(SaveProjectResult r)
    {
        if (!r.Documents.Any(d => d.NeedsContentCheck)) return r;
        string? sln = session.ActiveSolutionPath();
        if (string.IsNullOrEmpty(sln) || !File.Exists(sln)) return r;

        IReadOnlyList<PlcProjectFile> projects;
        try { projects = PlcSourceFiles.FindPlcProjects(sln); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return r; }

        var documents = r.Documents.Select(d => d.NeedsContentCheck && SameAsXae(d.Path, projects) ? d with { ContentMatchesXae = true } : d).ToList();
        if (!documents.Any(d => d.ContentMatchesXae)) return r;
        var failures = r.Failures ?? [];
        bool ok = SaveProjectReport.NotSaved(documents).Count == 0 && failures.Count == 0;
        return r with { Success = ok, Documents = documents, Message = SaveProjectReport.Message(r.SolutionPath, documents, failures) };
    }

    private bool SameAsXae(string documentPath, IReadOnlyList<PlcProjectFile> projects)
    {
        string file = SavedDocument.FileOf(documentPath);
        var project = projects.FirstOrDefault(p => Path.GetDirectoryName(p.PlcprojPath) is { } dir &&
            file.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (project is null) return false;
        try
        {
            var onDisk = PlcSourceFiles.ParseSections(File.ReadAllText(file));
            var inXae = session.ReadPlcObjectSections(project.PlcName,
                Path.GetRelativePath(Path.GetDirectoryName(project.PlcprojPath)!, file));
            return inXae.Any(s => s.Key is "decl" or "impl") && PlcSourceFiles.Differences(onDisk, inXae).Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException
                                       or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    public string CloseProject(bool saveFirst)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        var path = session.ActiveSolutionPath();
        CloseSolutionResult r;
        try { r = session.CloseSolution(saveFirst); }
        catch (Exception ex) { return $"[Error] Close failed: {ex.Message}"; }

        string target = path is null ? "" : $": {path}";
        string note = r.SavePrompt is null
            ? ""
            : $" XAE save prompt: {r.SavePrompt}.";
        if (r.ShellSaveFallback)
            note += " (The explicit save left items dirty, so the XAE's own save-on-close was used.)";

        // Read-back: a cancelled/unanswered prompt leaves the solution open.
        bool stillOpen;
        try { stillOpen = session.HasOpenSolution(); }
        catch (Exception) { stillOpen = false; } // unreadable — the close call itself returned normally
        if (stillOpen)
            return $"[Error] The solution is still open after the close{target}.{note}";
        if (r.SavePromptFailed)
            return $"[Error] Closed{target}, but the save prompt was not answered as asked.{note}";

        session.PlcWrites.Clear();
        string verb = saveFirst ? "Saved and closed" : "Closed (without save)";
        string closed = $"{verb}{(path is null ? "." : target)}{note}";
        string? referenceWarn = saveFirst ? MissingReferencesWarn(path) : null;
        if (SolutionPathMatch.Equal(OpenedWithMissingReferences?.SolutionPath, path))
            OpenedWithMissingReferences = null;
        return referenceWarn is null ? closed : $"{referenceWarn}\n{closed}";
    }

    // The solution was opened over missing .xti references (allowMissingReferences=true): a save writes
    // that broken configuration. Warned, not refused — the override was deliberate.
    private string? MissingReferencesWarn(string? solutionPath = null)
    {
        var memo = OpenedWithMissingReferences;
        if (memo is null) return null;
        solutionPath ??= session.ActiveSolutionPath();
        if (!SolutionPathMatch.Equal(memo.SolutionPath, solutionPath)) return null;
        return $"[Warn] The project was opened with missing file references ({memo.Description}) — the saved .tsproj " +
               "may no longer reference those nodes.";
    }
}
