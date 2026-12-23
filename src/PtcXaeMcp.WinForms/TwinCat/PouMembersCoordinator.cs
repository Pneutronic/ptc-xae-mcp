namespace PtcXaeMcp.WinForms.TwinCat;

// Orchestrates the feature/pou-handling tools: structured POU members
// (list/add/read/write), object lifecycle (delete/rename), and PLCopen
// interchange (export/import).
//
// Same shape as PlcCodeCoordinator: each method does cheap input validation
// first, then SessionGuards.RequireOpenSolution, then delegates to the session
// and turns exceptions into "[Error] ..." summaries. WritePouMember reuses the
// ST-only refusal contract from WritePouBody.
internal sealed class PouMembersCoordinator(ITwinCatSession session)
{
    // METHOD is supported again (issue #19): the earlier TC3-4026.22
    // "Name mismatch" on a freshly-created FB was caused by the multi-element
    // {lang, ret} string-array vInfo; the session now adds methods with the
    // scalar language-string vInfo (the shape the working ACTION path uses,
    // and the documented Infosys default), with documented fallbacks.
    /// <summary>How long the PLCopen import read-back waits for the imported objects to appear. Test seam.</summary>
    internal TimeSpan ImportSettleTimeout { get; init; } = TimeSpan.FromSeconds(15);

    private static readonly string[] AddableMemberKinds =
        [PlcMemberKind.Method, PlcMemberKind.Action, PlcMemberKind.Property,
         PlcMemberKind.Get, PlcMemberKind.Set];

    public (string Summary, IReadOnlyList<PouMemberEntry> Members) ListPouMembers(string pouPath)
    {
        if (string.IsNullOrWhiteSpace(pouPath))
            return ("[Error] pouPath is required.", Array.Empty<PouMemberEntry>());

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return (error, Array.Empty<PouMemberEntry>());

        IReadOnlyList<PouMemberEntry> members;
        try { members = session.ListPouMembers(pouPath); }
        catch (Exception ex) { return ($"[Error] {ex.Message}", Array.Empty<PouMemberEntry>()); }

        if (members.Count == 0)
            return ($"POU '{pouPath}' has no METHOD/ACTION/PROPERTY members.", members);

        int methods = members.Count(m => m.Kind == PlcMemberKind.Method);
        int actions = members.Count(m => m.Kind == PlcMemberKind.Action);
        int props = members.Count(m => m.Kind == PlcMemberKind.Property);
        return ($"Found {members.Count} member{(members.Count == 1 ? "" : "s")} " +
                $"({methods} METHOD, {actions} ACTION, {props} PROPERTY) in '{pouPath}'.",
                members);
    }

    public string AddPouMember(string pouPath, string kind, string name, string? returnType, string? implLanguage,
        string? accessors = null) =>
        AddPouMember(pouPath, kind, name, returnType, implLanguage, accessors, out _);

    /// <summary>As the legacy overload; <paramref name="createdPath"/> is the new member's tree path on success, else null.</summary>
    internal string AddPouMember(string pouPath, string kind, string name, string? returnType, string? implLanguage,
        string? accessors, out string? createdPath)
    {
        createdPath = null;
        if (string.IsNullOrWhiteSpace(pouPath))
            return "[Error] pouPath is required.";
        if (string.IsNullOrWhiteSpace(kind))
            return "[Error] kind is required (ACTION | PROPERTY | GET | SET).";
        if (string.IsNullOrWhiteSpace(name))
            return "[Error] name is required.";

        string normKind = kind.Trim().ToUpperInvariant();
        if (!AddableMemberKinds.Contains(normKind))
            return $"[Error] Unknown kind '{kind}'. Expected METHOD, ACTION, PROPERTY, GET, or SET.";

        if (!PropertyAccessorsParsing.TryParse(accessors, out var accessorsValue, out var accessorsError))
            return accessorsError!;
        if (accessorsValue != PropertyAccessors.Both && normKind != PlcMemberKind.Property)
            return $"[Error] accessors is only meaningful for kind=PROPERTY (got kind={normKind}).";

        // METHOD/ACTION/PROPERTY carry a caller-chosen identifier; reject a
        // reserved/invalid one up front with a clear message instead of letting
        // it surface as TC3's misleading "Name mismatch" (issue #19). GET/SET
        // create fixed "Get"/"Set" nodes, so their name is not validated here.
        if (normKind is PlcMemberKind.Method or PlcMemberKind.Action or PlcMemberKind.Property)
        {
            var nameError = IecIdentifier.Validate(name, $"{normKind} name");
            if (nameError is not null) return nameError;
        }

        // Unknown language -> [Error], never a silent ST (issue #148, B-8). Validated before any
        // session touch so a typo costs neither a logout nor a half-created member.
        var langError = PlcImplLanguage.Validate(implLanguage);
        if (langError is not null) return langError;
        string normLang = PlcImplLanguage.Normalize(implLanguage);
        // returnType is only meaningful for METHOD/PROPERTY; default BOOL.
        string? normReturn = string.IsNullOrWhiteSpace(returnType) ? null : returnType!.Trim();
        // GET/SET create fixed "Get"/"Set" nodes: report the real node name, not the ignored input.
        string normName = normKind switch
        {
            PlcMemberKind.Get => "Get",
            PlcMemberKind.Set => "Set",
            _ => name.Trim(),
        };

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        error = SessionGuards.RequirePlcNode(session, pouPath, "POU");
        if (error is not null) return error;
        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        try
        {
            var path = session.AddPouMember(pouPath, normKind, normName, normReturn, normLang, accessorsValue);
            createdPath = path;
            string accessorsNote = normKind == PlcMemberKind.Property && accessorsValue != PropertyAccessors.Both
                ? $" ({accessorsValue.ToString().ToUpperInvariant()} only)"
                : "";
            return $"Added {normKind} '{normName}'{accessorsNote} at {path}.";
        }
        catch (Exception ex)
        {
            return $"[Error] {ex.Message}";
        }
    }

    public (string Summary, PouBody? Body) ReadPouMember(string memberPath)
    {
        if (string.IsNullOrWhiteSpace(memberPath))
            return ("[Error] memberPath is required.", null);

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return (error, null);

        try
        {
            var body = session.ReadPouMember(memberPath);
            return ($"Read member '{memberPath}' ({body.Language}).", body);
        }
        catch (Exception ex)
        {
            return ($"[Error] {ex.Message}", null);
        }
    }

    public string WritePouMember(string memberPath, string? declaration, string? implementation,
        string? declarationFile = null, string? implementationFile = null)
    {
        if (string.IsNullOrWhiteSpace(memberPath))
            return "[Error] memberPath is required.";

        var decl = SourceTextInput.Resolve("declaration", declaration, declarationFile);
        if (decl.Error is not null) return decl.Error;
        var impl = SourceTextInput.Resolve("implementation", implementation, implementationFile);
        if (impl.Error is not null) return impl.Error;
        declaration = decl.Text;
        implementation = impl.Text;

        if (declaration is null && implementation is null)
            return "[Error] At least one of declaration or implementation must be supplied — " +
                   "inline, or from a file via declarationFile/implementationFile.";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        // Target read + ST-only check BEFORE the logout (issue #148, B-15): a wrong path or a
        // non-ST member must not cost a logout from a running plant.
        try
        {
            var existing = session.ReadPouMember(memberPath);
            if (!string.Equals(existing.Language, "ST", StringComparison.OrdinalIgnoreCase))
                return $"[Error] Member '{memberPath}' is implemented in {existing.Language}. Only ST members can be written through this tool.";
        }
        catch (Exception ex) { return McpErrors.EnsureError(ex.Message); }

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        try
        {
            session.WritePouMember(memberPath, declaration, implementation);
            return $"Wrote member '{memberPath}'." + SourceTextInput.FormatNotes(decl, impl);
        }
        catch (Exception ex)
        {
            return $"[Error] {ex.Message}";
        }
    }

    public string DeletePlcObject(string treePath)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required.";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        // Whitelist check BEFORE the logout (issue #148, LIVE-8 / B-4 / B-15): only PLC source
        // objects and their members are deletable, never the project root, the PLC instance,
        // References, a folder, or a node whose ItemType cannot be read.
        PlcNodeInfo node;
        try { node = session.ProbePlcNode(treePath); }
        catch (Exception ex) when (ComCall.IsBusy(ex)) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        catch (Exception ex) { return McpErrors.EnsureError(ex.Message); }
        var refusal = PlcDeletePolicy.Check(treePath, node);
        if (refusal is not null) return refusal;

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        // #109: an editor of the object that stays open after the delete blocks every later save with
        // "bufferAdapter is not a VsTextDocData" (TwinCAT 3.1.4024). Closing it first is best effort.
        try { session.ClosePlcObject(treePath); }
        catch (Exception ex) when (!ComCall.IsFinal(ex)) { }

        // #109: DeleteChild can throw after it removed the object (4024: "Objektverweis nicht festgelegt"); the
        // read-back below decides. An XAE blocked by a dialog is final: nothing is read back then.
        string? deleteError = null;
        try { session.DeletePlcObject(treePath); }
        catch (Exception ex) when (ComCall.IsFinal(ex)) { return $"[Error] {ex.Message}"; }
        catch (Exception ex) { deleteError = ex.Message; }

        // B-13 (issue #152): the delete is proven by an independent, re-resolved lookup — the
        // path must be gone. A DeleteChild that returns without effect is not a success.
        var gone = PlcTreeReadBack.RequireMissing(session, treePath,
            $"Delete of '{treePath}'");
        if (gone is not null) return deleteError is null ? gone : $"[Error] {deleteError}";

        string note = deleteError is null ? "" :
            $" The XAE reported an error during the delete ({deleteError}), but the object is gone.";
        return $"Deleted {PlcDeletePolicy.KindName(node.ItemType!.Value)} '{treePath}' (read-back: the path no longer resolves).{note} " +
               "(If it was referenced elsewhere, run twincat_build_plc to check the project still builds.)";
    }

    // folderName: a FOLDER may carry any file-system-safe name ("01_Application"), not only an IEC identifier.
    // updateReferences: how the XAE's "rename via refactoring" prompt is answered — false = "Nein" (default:
    // only the object is renamed), true = "Ja" (TwinCAT rewrites the references to the old name). The
    // result always says whether the prompt appeared and what was answered.
    public string RenamePlcObject(string treePath, string newName, bool folderName = false, bool updateReferences = false)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required.";
        if (string.IsNullOrWhiteSpace(newName))
            return "[Error] newName is required.";

        var nameError = folderName ? PlcFolderName.Validate(newName, "newName") : IecIdentifier.Validate(newName, "newName");
        if (nameError is not null) return nameError;

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        error = SessionGuards.RequirePlcNode(session, treePath, "PLC object");
        if (error is not null) return error;
        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        string newPath;
        string? prompt;
        bool promptFailed;
        try { (newPath, prompt, promptFailed) = session.RenamePlcObject(treePath, newName.Trim(), updateReferences); }
        catch (Exception ex) { return $"[Error] {ex.Message}"; }

        // B-13 (issue #152): re-resolve both paths — the new one must exist and (unless only the
        // case changed) the old one must be gone.
        var present = PlcTreeReadBack.RequirePresent(session, newPath,
            $"Rename of '{treePath}' to '{newName.Trim()}'");
        if (present is not null) return present + PromptSuffix(prompt);
        if (!string.Equals(newPath, treePath, StringComparison.OrdinalIgnoreCase))
        {
            var oldGone = PlcTreeReadBack.RequireMissing(session, treePath,
                $"Rename of '{treePath}' to '{newName.Trim()}'");
            if (oldGone is not null) return oldGone + PromptSuffix(prompt);
        }

        // The prompt was not answered as asked (updateReferences decides what TwinCAT does to the callers):
        // the rename landed, but not the way the caller requested.
        if (promptFailed)
            return $"[Error] Renamed '{treePath}' to '{newPath}', but {RefactoringNote(prompt, updateReferences, SettingIfSilent(prompt))}";

        return $"Renamed '{treePath}' to '{newPath}' (read-back: the new path resolves, the old one does not). " +
               RefactoringNote(prompt, updateReferences, SettingIfSilent(prompt));
    }

    // Only a silent rename (no prompt) depends on the refactoring option; reading the file is cheap and read-only.
    private static RenameRefactoringSetting SettingIfSilent(string? prompt) =>
        prompt is null ? PlcRefactoringOption.Probe() : RenameRefactoringSetting.Unknown;

    /// <summary>
    /// The result sentence about the XAE's "rename via refactoring" prompt — always present, so the caller
    /// knows whether TwinCAT asked and what was answered.
    /// </summary>
    internal static string RefactoringNote(string? prompt, bool updateReferences = false,
        RenameRefactoringSetting setting = RenameRefactoringSetting.Unknown) =>
        prompt is not null
            ? $"Refactoring prompt: {prompt}."
            // Issue #239 (decompiled): an Automation-Interface rename refactors SILENTLY when the XAE option
            // Refactoring > Navigator > "Beim Umbenennen von Objekten" is on, and renames only the element when off.
            : setting == RenameRefactoringSetting.Enabled
                ? updateReferences
                    ? "Refactoring prompt: none appeared. Callers renamed too: the XAE option 'Refactoring > Navigator > Beim Umbenennen von Objekten' is ON, so " +
                      "an Automation-Interface rename refactors silently (no prompt) - as requested by updateReferences=true."
                    : "Refactoring prompt: none appeared. updateReferences=false could NOT be enforced: the XAE option 'Refactoring > Navigator > Beim Umbenennen " +
                      "von Objekten' is ON, so an Automation-Interface rename refactors silently (no prompt) and the callers " +
                      "WERE renamed too. Turn the option off in the XAE (Tools > Options > TwinCAT > PLC Environment > " +
                      "Refactoring) to rename only the element."
            : setting == RenameRefactoringSetting.Disabled
                ? updateReferences
                    ? "Refactoring prompt: none appeared. updateReferences=true could NOT be honoured: the XAE option 'Refactoring > Navigator > Beim Umbenennen " +
                      "von Objekten' is OFF, so only the element was renamed and the callers still use the old name - " +
                      "rebuild (twincat_build_plc) and fix them, or turn the option on."
                    : "Refactoring prompt: none appeared. Callers untouched: the XAE option 'Refactoring > Navigator > Beim Umbenennen von Objekten' is OFF, so " +
                      "only the element was renamed - as requested by updateReferences=false."
            : updateReferences
                ? "Refactoring prompt: none appeared. The XAE may have updated the callers on its own or not at all — " +
                  "rebuild (twincat_build_plc) to check the callers of the old name."
                // Issue #239/#82: on 4024.22 and 4026.22 the XAE rewrote a caller WITHOUT asking, so "leave the callers" was
                // not enforceable. Say so instead of implying the callers still use the old name.
                : "Refactoring prompt: none appeared. updateReferences=false could NOT be enforced: the XAE may have " +
                  "renamed the callers on its own without asking (seen live on 4024.22 and 4026.22, issue #82). Search the " +
                  "project for the old and the new name and rebuild before relying on the callers.";

    private static string PromptSuffix(string? prompt) => prompt is null ? "" : $" (refactoring prompt: {prompt})";

    // The PLC project named by the caller, or the first one. The result names it when the solution has several.
    private (PlcProjectRef? Project, string Note, string? Error) TargetProject(string? plcProjectName)
    {
        try
        {
            var projects = session.ListPlcProjects();
            if (projects.Count == 0) return (null, "", "[Error] No PLC project is loaded in the open solution.");
            string? name = string.IsNullOrWhiteSpace(plcProjectName) ? null : plcProjectName.Trim();
            bool Is(string wanted, string actual) => string.Equals(wanted, actual, StringComparison.OrdinalIgnoreCase);
            var project = name is null
                ? projects[0]
                : projects.FirstOrDefault(p => Is(name, p.Name) || Is(name, p.ProjectName));
            if (project is null)
            {
                // The .plcproj name may differ from the PLC's name.
                string instance = session.ResolvePlcProject(name!).InstanceName;
                project = projects.FirstOrDefault(p => Is(instance, p.Name));
            }
            if (project is null)
                return (null, "", $"[Error] No PLC project '{name}' in the open solution (PLCs: {string.Join(", ", projects.Select(p => p.Name))}).");
            return (project, projects.Count > 1 ? $" PLC project: {project.Name}." : "", null);
        }
        catch (Exception ex) { return (null, "", McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message)); }
    }

    public string PlcOpenExport(string filePath, string selector, string? plcProjectName = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return "[Error] filePath is required.";
        if (string.IsNullOrWhiteSpace(selector))
            return "[Error] selector is required (e.g. \"POUs.FB_Foo;POUs.MAIN\").";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        var (project, note, projectError) = TargetProject(plcProjectName);
        if (project is null) return projectError!;

        // Exported next to the target: a failed export leaves an existing file as it was.
        string raw = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            session.PlcOpenExportFrom(project.Path, raw, selector.Trim());
            var (xml, bom) = PlcObjectCoordinator.ReadXml(raw);

            // The XAE leaves the parent folders out of the file; without them an import puts new objects at the project root.
            var paths = PathsByName(session.ListPous(project.Path));
            var (placed, structureError) = PlcOpenStructure.Place(xml, n => paths.TryGetValue(n, out string? p) ? project.FoldersOf(p) : null);
            PlcObjectCoordinator.WriteXml(raw, placed ?? xml, bom);
            File.Move(raw, filePath, overwrite: true);

            var incomplete = PlcOpenImportCheck.IncompleteData(xml);
            if (incomplete.Count > 0)
                return $"[Error] {filePath} was written, but it cannot be imported: the XAE exported no content for {string.Join(", ", incomplete)}. " +
                       "Export without the object(s) named, or transfer them with twincat_plc_read / twincat_plc_write." + note;
            return $"Exported PLCopen XML for '{selector}' to {filePath}.{note}" +
                   (structureError is null ? "" : $"\n[Warn] The folders of the objects are not in the file ({structureError}): an import puts new objects at the project root.");
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
        finally
        {
            try { File.Delete(raw); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only a leftover temporary file */ }
        }
    }

    private static Dictionary<string, string> PathsByName(IEnumerable<PouEntry> entries)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
            if (e.Kind != PouKind.Folder) map.TryAdd(e.Name, e.Path);
        return map;
    }

    // Maps the conflictMode string to the numeric option PlcOpenImport expects (PlcOpenConflict).
    // Default is Skip (3) — non-destructive — when the caller omits the mode.
    public static (bool Ok, int Code, string? Error) MapConflictMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return (true, PlcOpenConflict.Skip, null);
        return mode.Trim().ToUpperInvariant() switch
        {
            "NONE"    => (true, PlcOpenConflict.None, null),
            "RENAME"  => (true, PlcOpenConflict.Rename, null),
            "REPLACE" => (true, PlcOpenConflict.Replace, null),
            "SKIP"    => (true, PlcOpenConflict.Skip, null),
            _ => (false, -1,
                $"[Error] Unknown conflictMode '{mode}'. Expected None, Rename, Replace, or Skip."),
        };
    }

    public string PlcOpenImport(string filePath, string? conflictMode, string? plcProjectName = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return "[Error] filePath is required.";

        var (ok, code, modeError) = MapConflictMode(conflictMode);
        if (!ok) return modeError!;
        if (!File.Exists(filePath))
            return $"[Error] PLCopen file not found: {filePath}";

        // B-14 (issue #152): the objects the file carries, read before anything is touched — an
        // unreadable file or one without importable objects costs no logout.
        IReadOnlyList<string> fileObjects, incomplete;
        string xml;
        bool bom;
        try
        {
            (xml, bom) = PlcObjectCoordinator.ReadXml(filePath);
            fileObjects = PlcOpenImportCheck.ObjectNames(xml);
            incomplete = PlcOpenImportCheck.IncompleteData(xml);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return $"[Error] '{filePath}' is not a readable PLCopen XML file: {ex.Message}";
        }
        if (fileObjects.Count == 0)
            return $"[Error] '{filePath}' contains no POU, DUT, GVL or INTERFACE — nothing to import.";
        if (incomplete.Count > 0)
            return $"[Error] '{filePath}' cannot be imported: it has no content for {string.Join(", ", incomplete)}, and the XAE refuses " +
                   "the whole file for that. Nothing was changed. Export again without the object(s) named.";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        var (project, note, projectError) = TargetProject(plcProjectName);
        if (project is null) return projectError!;

        IReadOnlyList<PouEntry> before;
        try { before = session.ListPous(project.Path).ToList(); }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)); }

        var existing = PathsByName(before);
        var conflicts = fileObjects.Where(existing.ContainsKey).ToList();
        if (code == PlcOpenConflict.None && conflicts.Count > 0)
            return $"[Error] {conflicts.Count} object(s) of the file already exist: {string.Join(", ", conflicts)}. Nothing was changed. " +
                   $"Choose conflictMode Replace, Rename or Skip.{note}";

        // An existing object is replaced (or gets its copy) where it is; a new one goes where the file's structure puts it.
        string importXml = xml;
        if (code is PlcOpenConflict.Replace or PlcOpenConflict.Rename && conflicts.Count > 0)
        {
            var (placed, structureError) = PlcOpenStructure.Place(xml, n => existing.TryGetValue(n, out string? p) ? project.FoldersOf(p) : null);
            if (placed is not null) importXml = placed;
            else if (code == PlcOpenConflict.Replace && conflicts.Any(n => project.FoldersOf(existing[n]) is not { Count: 0 }))
                return $"[Error] '{filePath}' cannot replace objects in their folders: {structureError}. The XAE would move them to the " +
                       $"project root. Nothing was changed.{note}";
        }

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        string importFile = Path.Combine(Path.GetTempPath(), $"ptc-xae-mcp-import-{Guid.NewGuid():N}.xml");
        try
        {
            PlcObjectCoordinator.WriteXml(importFile, importXml, bom);
            session.PlcOpenImportInto(project.Path, importFile, code);
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError($"PLCopen import from {filePath} failed: {(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message)}{note}");
        }
        finally
        {
            try { File.Delete(importFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only a leftover temporary file */ }
        }

        // The imported objects appear in a separate tree walk only after a settle lag (live, TC 4026.22:
        // the renamed copies of conflictMode=Rename were missing from the first re-read) — poll.
        PlcOpenImportCheck.Outcome outcome;
        var deadline = DateTime.UtcNow + ImportSettleTimeout;
        HashSet<string>? lastPaths = null;
        while (true)
        {
            IReadOnlyList<PouEntry> after;
            try { after = session.ListPous(project.Path).ToList(); }
            catch (Exception ex)
            {
                return McpErrors.EnsureError($"PLCopen import from {filePath} was sent, but the PLC tree could not be " +
                                             $"re-read to confirm it: {ComCall.Describe(ex)}");
            }
            outcome = PlcOpenImportCheck.Evaluate(fileObjects, before, after, code);
            // Settled is only believed once two reads agree: an unwanted copy may appear after the first one.
            var paths = after.Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool stable = lastPaths is not null && lastPaths.SetEquals(paths);
            lastPaths = paths;
            if ((outcome.Settled && stable) || DateTime.UtcNow >= deadline) break;
            Thread.Sleep(500);
        }
        return outcome.Error is not null
            ? $"[Error] PLCopen import from {filePath} did not land as expected: {outcome.Error} ({outcome.Summary}){note}"
            : $"Imported PLCopen XML from {filePath} (conflictMode={ModeName(code)}): {outcome.Summary} (read-back: PLC tree before/after).{note}";
    }

    private static string ModeName(int code) => code switch
    {
        PlcOpenConflict.None => "None",
        PlcOpenConflict.Replace => "Replace",
        PlcOpenConflict.Rename => "Rename",
        _ => "Skip",
    };
}
