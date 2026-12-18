using System.Globalization;
using System.Text;
using System.Windows.Automation;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

// ---- safety projects: add an existing one, its target system, the physical device of a hardware alias device ----
//
// 1. Add: documented Automation Interface call (TE1000 "Creating and handling safety projects"):
//    TISC.CreateChild(name, subType, "", <.splcproj>) with subType 0 = copy, 1 = move, 2 = in place (name "").
//    Live 2026-12-17 (4026.22): the copy lands in <tsproj folder>\<name>\, the new TISC child has ItemType 800 and
//    its ProduceXml carries SafetyProjectDef/ProjectPath.
// 2. and 3. have no Automation Interface: the safety project's tree (TISC^<p>^<p> Project) offers no target-system
//    node and its ConsumeXml only knows the export command, and the alias devices' tree items carry no link. Both are
//    therefore set the way a person does it, in the TwinSAFE editor, which writes the files and their checksums:
//    - target system: the safety project's property page "Target System" (DTE command Project.Properties while a
//      group of the project is the active document), its WinForms controls mTargetSystemCombobox and
//      mBMapTargetSystemButton, and the dialog with mTerminalsTreeview / mOkButton; saved with File.SaveAll and
//      read back from TargetSystemConfig.xml (TargetSystemSubType, TargetSystemObjectId).
//    - alias device: the .sds editor's Linking tab (WPF, class SafeLinkingTabView: the I/O device box follows the
//      linking-mode combo box, its map button follows the box) and the native dialog with tree id 1647, OK id 1,
//      Cancel id 2; saved through the document and read back from the .sds (SafetyAliasDevice/ObjectId).
//    Both compare the saved ObjectId with the ObjectId the system manager gives the I/O item.
// Nothing here computes a checksum, verifies, downloads or activates the safety project.
internal sealed partial class TwinCatComSession
{
    private const string TargetPageControl = "HSafetyPLCPropertyPageControl";
    private const string TargetPageButton = "PropPage_ae66f0936ec84b5487036e9882af20bd";
    private const string TargetCombo = "mTargetSystemCombobox";
    private const string TargetMapButton = "mBMapTargetSystemButton";
    private const string TargetChosenBox = "mChosenTerminalTextBox";
    private const string TargetDialogTree = "mTerminalsTreeview";
    private const string TargetDialogOk = "mOkButton";
    private const string TargetDialogCancel = "mCancelButton";
    private const string DesignerView = "ApplicationDesignerView";
    private const int ChannelDialogTreeId = 1647;
    private static readonly TimeSpan EditorStepTimeout = TimeSpan.FromSeconds(30);

    // ---- 1. add an existing safety project -----------------------------------------------------------------------

    public string SafetyProjectAddExisting(string splcprojPath, PlcProjectAddMode mode)
    {
        string name = SafetyProjectSetup.ProjectNameOf(splcprojPath);
        (object tisc, string tsprojDir) = ComBusyRetry.Run(() =>
        {
            dynamic sysMan = GetActiveTcSysManager();
            object root = LookupTreeItemOrNull(sysMan, "TISC")
                ?? throw new InvalidOperationException("The open TwinCAT project has no SAFETY node (TISC). Nothing was changed.");
            return (root, Path.GetDirectoryName(TsprojPath((object)GetActiveTcDte())) ?? string.Empty);
        }, OpenTimeout);

        var before = ComBusyRetry.Run(() => SafetyProjectNodes(tisc), OpenTimeout);
        if (SafetyProjectSetup.CheckNotInSolution(name, splcprojPath, before.Select(b => (b.Name, b.ProjectPath))) is { } taken)
            throw new InvalidOperationException(taken);

        if (mode != PlcProjectAddMode.InPlace && tsprojDir.Length > 0)
        {
            string target = Path.Combine(tsprojDir, name);
            string source = Path.GetDirectoryName(Path.GetFullPath(splcprojPath)) ?? string.Empty;
            if (Directory.Exists(target) && !string.Equals(Path.GetFullPath(target), source, StringComparison.OrdinalIgnoreCase)
                && Directory.EnumerateFileSystemEntries(target).Any())
                throw new InvalidOperationException(
                    $"Mode {mode.ToString().ToUpperInvariant()} would put the project into '{target}', which exists and is not empty. " +
                    "Nothing was changed. Use mode IN_PLACE or move that folder away first.");
        }

        // A busy reject means CreateChild did not run, so the retry cannot add the project twice.
        ComBusyRetry.Run(() =>
        {
            try { ((dynamic)tisc).CreateChild(mode == PlcProjectAddMode.InPlace ? string.Empty : name, (int)mode, string.Empty, splcprojPath); }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"TISC.CreateChild('{name}', {(int)mode}, '', '{splcprojPath}') failed: {Innermost(ex)}", ex);
            }
        }, PlcProjectTimeout);

        var after = AfterMutation(() => SafetyProjectNodes(tisc));
        var added = after.Where(a => !before.Any(b => string.Equals(b.Name, a.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (added.Count != 1)
            throw new InvalidOperationException(
                $"After CreateChild the SAFETY node lists {added.Count.ToString(CultureInfo.InvariantCulture)} new project(s) " +
                $"({string.Join(", ", added.Select(a => a.Name))}); expected one. Check the solution in the XAE before saving it.");
        var project = added[0];
        if (project.ProjectPath is null || !File.Exists(project.ProjectPath))
            throw new InvalidOperationException(
                $"Safety project '{project.Name}' was added, but its project file '{project.ProjectPath ?? "(none)"}' is not on disk. " +
                "Check the solution in the XAE before saving it.");

        SaveAll();
        string tsproj = ComBusyRetry.Run(() => TsprojPath((object)GetActiveTcDte()), OpenTimeout);
        bool listed = TsprojListsSafetyProject(tsproj, project.Name);

        string how = mode switch
        {
            PlcProjectAddMode.Copy => "copied into the solution (source unchanged)",
            PlcProjectAddMode.Move => "moved into the solution",
            _ => "referenced where it is",
        };
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Added safety project '{project.Name}' — {how}.");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Project file: {project.ProjectPath}");
        string tsprojFile = Path.GetFileName(tsproj);
        sb.Append("  read-back: TISC^").Append(project.Name).Append(" (Safety Project) with that project file; ")
          .AppendLine(listed ? tsprojFile + " lists it under <Safety> after saving." : "[Warn] " + tsprojFile + " does not list it under <Safety> after saving.");
        sb.AppendLine("  Not done: target system, I/O links, verification. Set the target system with twincat_safety_target_system; " +
                      "a person runs 'Verify Complete Safety Project' in the TwinSAFE editor before any download.");
        return sb.ToString();
    }

    // ---- 2. target system ------------------------------------------------------------------------------------------

    public string SafetyTargetSystem(string? project, string? targetType, string? ioDevicePath, bool? deletePreviousProcessImage)
    {
        var (name, splcproj) = ResolveSafetyProject(project);
        string configPath = Path.Combine(Path.GetDirectoryName(splcproj)!, SafetyProjectSetup.TargetSystemConfigFile);
        SafetyTargetSystemInfo current = SafetyProjectSetup.ReadTargetSystem(configPath);

        if (targetType is null && ioDevicePath is null)
            return DescribeTargetSystem(name, configPath, current, "Target system of");

        IReadOnlyList<string>? ioSegments = null;
        long? expectedId = null;
        if (ioDevicePath is not null)
        {
            ioSegments = SafetyProjectSetup.SplitIoPath(ioDevicePath, "ioDevice", out string? pathError)
                ?? throw new InvalidOperationException(pathError);
            expectedId = ObjectIdOf(string.Join("^", ioSegments))
                ?? throw new InvalidOperationException($"ioDevice '{ioDevicePath}' is not in the I/O tree of the open project. Nothing was changed.");
            if (current.ObjectId is not (null or 0) && current.ObjectId != expectedId && deletePreviousProcessImage is null)
                throw new InvalidOperationException(
                    $"Safety project '{name}' is linked to '{current.ObjectName}' ({Fmt(current.ObjectId)}); on a new link the TwinSAFE editor asks " +
                    "whether to delete the process image of that device. Nothing was changed. Call again with previousProcessImage KEEP or DELETE.");
        }

        IntPtr main = ComBusyRetry.Run(() => (IntPtr)TryGetXaeMainWindow(GetActiveTcDte()), OpenTimeout);
        if (FindDesignerTab(main, name) is { } tab && tab.Current.Name.EndsWith('*'))
            throw new InvalidOperationException(
                $"The property pages of safety project '{name}' are open with unsaved changes. Nothing was changed. Save or close them in the XAE first.");

        IntPtr page = OpenTargetSystemPage(main, name, splcproj);
        string? wantType = targetType?.Trim();
        try
        {
            IntPtr combo = RequireControl(page, TargetCombo, "target-system list");
            var types = SafetyEditorWindows.ComboItems(combo);
            int index = SafetyEditorWindows.ComboIndex(combo);
            string shownType = index >= 0 && index < types.Count ? types[index] : "(none)";
            if (wantType is not null && !string.Equals(shownType, wantType, StringComparison.OrdinalIgnoreCase))
            {
                int want = types.ToList().FindIndex(t => string.Equals(t, wantType, StringComparison.OrdinalIgnoreCase));
                if (want < 0)
                    throw new InvalidOperationException(
                        $"targetType '{wantType}' is not in the editor's list ({string.Join(", ", types)}). Nothing was changed.");
                SafetyEditorWindows.SelectComboIndex(combo, want);
                Thread.Sleep(1000);
                RefuseOnEditorQuestion(main, "after choosing the target system");
                if (SafetyEditorWindows.ComboIndex(combo) != want)
                    throw new InvalidOperationException($"The editor did not take target system '{wantType}'.");
            }

            if (ioSegments is not null)
            {
                IntPtr map = RequireControl(page, TargetMapButton, "button that links the I/O device");
                SafetyEditorWindows.PostClick(map);
                IntPtr dialog = WaitForEditorDialog(main, d => SafetyEditorWindows.FindSingle(d, TargetDialogTree) != IntPtr.Zero)
                    ?? throw new InvalidOperationException("The editor's dialog for choosing the I/O device did not open.");
                PickInDialog(dialog, SafetyEditorWindows.FindSingle(dialog, TargetDialogTree),
                    SafetyEditorWindows.FindSingle(dialog, TargetDialogOk), SafetyEditorWindows.FindSingle(dialog, TargetDialogCancel), ioSegments);
                RefuseOnEditorQuestion(main, "after choosing the I/O device");
                string chosen = SafetyEditorWindows.Text(RequireControl(page, TargetChosenBox, "I/O device box"));
                if (!string.Equals(chosen.Trim(), ioSegments[^1], StringComparison.Ordinal))
                    throw new InvalidOperationException($"After OK the page shows '{chosen}' as I/O device, not '{ioSegments[^1]}'.");
            }
        }
        catch (InvalidOperationException ex) when (!ex.Message.EndsWith("Nothing was changed.", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                ex.Message + " Nothing was saved, but the property page of the safety project may hold unsaved changes now: " +
                "close it in the XAE WITHOUT saving.", ex);
        }

        // On saving a new I/O device the editor asks "Delete process image from previous target system?" (live 4026.22);
        // Save All blocks until it is answered, so a watcher answers it with the caller's choice meanwhile.
        using (var cancelWatch = new CancellationTokenSource())
        {
            bool expectQuestion = expectedId is not null && current.ObjectId is not (null or 0) && current.ObjectId != expectedId;
            Task watcher = expectQuestion
                ? Task.Run(() =>
                {
                    try
                    {
                        while (!cancelWatch.IsCancellationRequested && !AnswerPreviousImageQuestion(main, current, deletePreviousProcessImage))
                            Thread.Sleep(150);
                    }
                    catch (InvalidOperationException ex) when (ComCall.NotBusy(ex)) { /* Win32 only; the question then stays for a person */ }
                    catch (System.ComponentModel.Win32Exception) { /* likewise */ }
                })
                : Task.CompletedTask;
            try { ComBusyRetry.Run(() => { ((dynamic)GetActiveTcDte()).ExecuteCommand("File.SaveAll", string.Empty); }, SaveCloseTimeout); }
            finally
            {
                cancelWatch.Cancel();
                watcher.Wait(TimeSpan.FromSeconds(5));
            }
        }
        SafetyEditorWindows.WaitUntil(() => FindDesignerTab(main, name) is { } t && !t.Current.Name.EndsWith('*'), EditorStepTimeout);

        SafetyTargetSystemInfo saved = SafetyProjectSetup.ReadTargetSystem(configPath);
        var problems = new List<string>();
        if (wantType is not null && !string.Equals(saved.SubType, wantType, StringComparison.OrdinalIgnoreCase))
            problems.Add($"TargetSystemSubType is '{saved.SubType}', not '{wantType}'");
        if (expectedId is not null && saved.ObjectId != expectedId)
            problems.Add($"TargetSystemObjectId is {Fmt(saved.ObjectId)}, the I/O item has {SafetyProjectSetup.FormatObjectId(expectedId.Value)}");
        if (problems.Count > 0)
            throw new InvalidOperationException($"Read-back of {configPath} does not match: {string.Join("; ", problems)}.");

        CloseDesignerTab(main, name);
        return DescribeTargetSystem(name, configPath, saved, "Set the target system of") +
               "  read-back: TargetSystemConfig.xml as saved by the TwinSAFE editor" +
               (expectedId is not null ? $"; its ObjectId equals that of {string.Join("^", ioSegments!)}" : string.Empty) + ".\n" +
               "  Not done: safe address, verification, download. A person runs 'Verify Complete Safety Project' in the TwinSAFE editor.\n";
    }

    // ---- 3. physical device of a hardware alias device ---------------------------------------------------------------

    public string SafetyAliasDevicePhysical(string? project, string aliasDevice, string? ioPath)
    {
        var (name, splcproj) = ResolveSafetyProject(project);
        var snapshot = SafetyProjectSnapshot.Load(splcproj);
        var matches = snapshot.AliasDevices
            .Where(a => string.Equals(Path.GetFileNameWithoutExtension(a.IncludePath.Replace('/', '\\').Split('\\')[^1]), aliasDevice, StringComparison.Ordinal))
            .ToList();
        if (matches.Count != 1)
            throw new InvalidOperationException(matches.Count == 0
                ? $"Safety project '{name}' has no alias device '{aliasDevice}' (twincat_safety_list lists them). Nothing was changed."
                : $"Safety project '{name}' has {matches.Count} alias devices named '{aliasDevice}' ({string.Join(", ", matches.Select(m => m.IncludePath))}); rename one first.");
        string sdsPath = Path.Combine(Path.GetDirectoryName(splcproj)!, matches[0].IncludePath);
        SafetyHardwareAliasInfo current = SafetyProjectSetup.ReadHardwareAlias(sdsPath);

        if (ioPath is null)
            return DescribeAlias(aliasDevice, sdsPath, current, ObjectPathOf(current.ObjectId), "Alias device");

        IReadOnlyList<string> segments = SafetyProjectSetup.SplitIoPath(ioPath, "ioDevice", out string? pathError)
            ?? throw new InvalidOperationException(pathError);
        if (ObjectIdOf(string.Join("^", segments)) is null)
            throw new InvalidOperationException($"ioDevice '{ioPath}' is not in the I/O tree of the open project. Nothing was changed.");

        object item = ComBusyRetry.Run(() => FindSafetyProjectItem(GetActiveTcDte(), sdsPath, splcproj), OpenTimeout)
            ?? throw new InvalidOperationException(
                $"'{matches[0].IncludePath}' is in the .splcproj but the XAE has no project item for it. Nothing was changed. " +
                "Close and reopen the solution so the XAE loads the safety project as it is on disk.");
        if (ComBusyRetry.Run(() => SafetyDocumentIsDirty(item), OpenTimeout))
            throw new InvalidOperationException($"The editor of alias device '{aliasDevice}' has unsaved changes. Nothing was changed. Save or discard them first.");

        IntPtr main;
        try
        {
            main = ComBusyRetry.Run(() =>
            {
                dynamic window = ((dynamic)item).Open(VsViewKindPrimary);
                window.Visible = true;
                return (IntPtr)TryGetXaeMainWindow(GetActiveTcDte());
            }, OpenTimeout);
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException($"The XAE could not open alias device '{aliasDevice}' in the TwinSAFE editor: {DescribeComError(ex)}. Nothing was changed.", ex);
        }

        (AutomationElement ioBox, AutomationElement mapButton) = FindLinkingControls(main, aliasDevice);
        string before = ValueOf(ioBox);
        if (!mapButton.Current.IsEnabled)
            throw new InvalidOperationException($"The editor does not offer to choose the I/O device of '{aliasDevice}' (its button is disabled). Nothing was changed.");
        ((InvokePattern)mapButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

        IntPtr dialog = WaitForEditorDialog(main, d => SafetyEditorWindows.ClassOf(d) == "#32770"
                && SafetyEditorWindows.ClassOf(SafetyEditorWindows.DialogItem(d, ChannelDialogTreeId)).Contains("TreeView", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The editor's dialog for choosing the physical channel did not open. Nothing was changed.");
        PickInDialog(dialog, SafetyEditorWindows.DialogItem(dialog, ChannelDialogTreeId),
            SafetyEditorWindows.DialogItem(dialog, 1), SafetyEditorWindows.DialogItem(dialog, 2), segments);

        string shown = SafetyEditorWindows.WaitFor(() => { string v = ValueOf(ioBox); return v != before ? v : null; }, EditorStepTimeout) ?? before;
        if (!IsSameOrBelow(shown, string.Join("^", segments)))
        {
            string dropped = DiscardSafetyDocument(item);
            throw new InvalidOperationException($"After OK the editor shows '{shown}' as I/O device, not '{ioPath}'. {dropped}");
        }

        bool notValid = AfterMutation(() => SaveSafetyDocument(item, main));
        SafetyHardwareAliasInfo saved = SafetyProjectSetup.ReadHardwareAlias(sdsPath);
        long? expected = ObjectIdOf(shown);
        if (expected is null || saved.ObjectId != expected)
            throw new InvalidOperationException(
                $"Read-back of {sdsPath} does not match: ObjectId {Fmt(saved.ObjectId)}, the I/O item '{shown}' has {Fmt(expected)}.");

        return DescribeAlias(aliasDevice, sdsPath, saved, shown, "Linked alias device") +
               $"  read-back: the .sds as saved by the TwinSAFE editor; its ObjectId equals that of {shown}.\n" +
               "  Not done: FSoE address, verification, download. A person runs 'Verify Complete Safety Project' in the TwinSAFE editor.\n" +
               (notValid ? "[Warn] The editor saved although the project does not validate yet (it asked and was answered Yes).\n" : string.Empty);
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    private sealed record SafetyProjectNode(string Name, string? ProjectPath);

    private static List<SafetyProjectNode> SafetyProjectNodes(object tisc)
    {
        var list = new List<SafetyProjectNode>();
        foreach (object child in Children(tisc))
        {
            int type = ComCall.ReadProp(() => (int)((dynamic)child).ItemType, -1);
            if (type != SafetyItemType.SafetyProject) continue;
            string name = NameOf(child);
            string? path = null;
            try
            {
                string xml = (string)((dynamic)child).ProduceXml(false);
                path = XDocument.Parse(xml).Root?.Element("SafetyProjectDef")?.Element("ProjectPath")?.Value;
            }
            catch (Exception ex) when (ComCall.NotBusy(ex) && ex is not OutOfMemoryException) { }
            list.Add(new SafetyProjectNode(name, string.IsNullOrWhiteSpace(path) ? null : path.Trim()));
        }
        return list;
    }

    // The safety project to work on: the one named, or the only one of the solution.
    private (string Name, string SplcprojPath) ResolveSafetyProject(string? project)
    {
        var nodes = ComBusyRetry.Run(() =>
        {
            object tisc = LookupTreeItemOrNull(GetActiveTcSysManager(), "TISC")
                ?? throw new InvalidOperationException(NoSafetyProject);
            return SafetyProjectNodes(tisc);
        }, OpenTimeout);
        if (nodes.Count == 0) throw new InvalidOperationException(NoSafetyProject);
        SafetyProjectNode? node = project is null
            ? (nodes.Count == 1 ? nodes[0] : null)
            : nodes.FirstOrDefault(n => string.Equals(n.Name, project, StringComparison.OrdinalIgnoreCase));
        if (node is null)
            throw new InvalidOperationException(project is null
                ? $"The solution has {nodes.Count} safety projects ({string.Join(", ", nodes.Select(n => n.Name))}); name one with project."
                : $"No safety project '{project}' in the solution. Present: {string.Join(", ", nodes.Select(n => n.Name))}.");
        if (node.ProjectPath is null || !File.Exists(node.ProjectPath))
            throw new InvalidOperationException($"The project file of safety project '{node.Name}' ('{node.ProjectPath ?? "(none)"}') is not on disk.");
        return (node.Name, node.ProjectPath);
    }

    private static string TsprojPath(object dteObject)
    {
        dynamic dte = dteObject;
        dynamic projects = dte.Solution.Projects;
        int count = (int)projects.Count;
        for (int i = 1; i <= count; i++)
        {
            int idx = i;
            string full = ComCall.ReadProp(() => (string)projects.Item(idx).FullName, string.Empty) ?? string.Empty;
            if (full.EndsWith(".tsproj", StringComparison.OrdinalIgnoreCase)) return full;
        }
        throw new InvalidOperationException("The open solution has no TwinCAT project (.tsproj).");
    }

    private static bool TsprojListsSafetyProject(string tsproj, string name)
    {
        try
        {
            XElement? safety = XDocument.Load(tsproj).Root?.Descendants("Safety").FirstOrDefault();
            return safety?.Elements("Project").Any(p =>
                string.Equals(Path.GetFileNameWithoutExtension((string?)p.Attribute("File") ?? string.Empty), name, StringComparison.OrdinalIgnoreCase)
                || string.Equals((string?)p.Attribute("Name"), name, StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch (IOException) { return false; }
        catch (System.Xml.XmlException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // ObjectId the system manager gives the I/O item at path; null when the path does not resolve.
    private long? ObjectIdOf(string path) => ComBusyRetry.Run(() =>
    {
        dynamic? node = LookupTreeItemOrNull(GetActiveTcSysManager(), path);
        if (node is null) return (long?)null;
        string xml = (string)node.ProduceXml(false);
        return SafetyProjectSetup.ParseObjectId(XDocument.Parse(xml).Root?.Element("ObjectId")?.Value);
    }, OpenTimeout);

    // The I/O path of an ObjectId: EtherCAT devices, boxes and the modules of their slots. A box lists its modules
    // only in its XML (Slot/Module/Name; ChildCount is 0, live 4026.22), so each is looked up by path.
    private string? ObjectPathOf(long? objectId)
    {
        if (objectId is null or 0) return null;
        return ComBusyRetry.Run(() =>
        {
            object sysMan = GetActiveTcSysManager();
            object? tiid = LookupTreeItemOrNull(sysMan, "TIID");
            return tiid is null ? null : FindByObjectId(sysMan, tiid, objectId.Value, depth: 0);
        }, OpenTimeout);
    }

    private static string? FindByObjectId(object sysMan, object node, long id, int depth)
    {
        if (depth > 12) return null;
        foreach (object child in Children(node))
        {
            int type = ComCall.ReadProp(() => (int)((dynamic)child).ItemType, -1);
            // 2 = device, 5 = box (live values); variables and their groups are not searched.
            if (type is not (2 or 5)) continue;
            XElement? root;
            try { root = XDocument.Parse((string)((dynamic)child).ProduceXml(false)).Root; }
            catch (Exception ex) when (ComCall.NotBusy(ex) && ex is not OutOfMemoryException) { continue; }
            string? path = root?.Element("PathName")?.Value;
            if (path is null) continue;
            if (SafetyProjectSetup.ParseObjectId(root!.Element("ObjectId")?.Value) == id) return path;
            foreach (string module in root.Descendants("Module").Select(m => m.Element("Name")?.Value?.Trim() ?? string.Empty).Where(n => n.Length > 0).Distinct())
            {
                dynamic? m = LookupTreeItemOrNull(sysMan, path + "^" + module);
                if (m is null) continue;
                string mx;
                try { mx = (string)m.ProduceXml(false); }
                catch (Exception ex) when (ComCall.NotBusy(ex)) { continue; }
                if (SafetyProjectSetup.ParseObjectId(XDocument.Parse(mx).Root?.Element("ObjectId")?.Value) == id) return path + "^" + module;
            }
            if (FindByObjectId(sysMan, child, id, depth + 1) is { } found) return found;
        }
        return null;
    }

    private static string Fmt(long? id) => id is null or 0 ? "(none)" : SafetyProjectSetup.FormatObjectId(id.Value);

    private static bool IsSameOrBelow(string shown, string wanted) =>
        string.Equals(shown, wanted, StringComparison.Ordinal) || shown.StartsWith(wanted + "^", StringComparison.Ordinal);

    // Opens the project's property pages on "Target System" (behind the user's work) and returns the page control.
    private static IntPtr OpenTargetSystemPage(IntPtr main, string projectName, string splcproj)
    {
        IntPtr view = FindDesignerView(main, projectName);
        if (view == IntPtr.Zero)
        {
            // Project.Properties acts on the active document's project: make a group of this project the active one.
            var groups = SafetyProjectSnapshot.Load(splcproj).Structure.Groups;
            if (groups.Count == 0)
                throw new InvalidOperationException($"Safety project '{projectName}' has no group, so its property pages cannot be opened here. Nothing was changed.");
            string sal = Path.Combine(Path.GetDirectoryName(splcproj)!, groups[0]);
            ComBusyRetry.Run(() =>
            {
                dynamic dte = GetActiveTcDte();
                object item = FindSafetyProjectItem(dte, sal, splcproj)
                    ?? throw new InvalidOperationException($"The XAE has no project item for '{groups[0]}'. Nothing was changed.");
                dynamic window = ((dynamic)item).Open(VsViewKindPrimary);
                window.Visible = true;
                window.Activate();
                dte.ExecuteCommand("Project.Properties", string.Empty);
            }, OpenTimeout);
            view = SafetyEditorWindows.WaitFor(() => { IntPtr v = FindDesignerView(main, projectName); return v == IntPtr.Zero ? null : (object)v; }, EditorStepTimeout) is IntPtr found
                ? found
                : throw new InvalidOperationException($"The property pages of safety project '{projectName}' did not open. Nothing was changed.");
        }

        IntPtr page = SafetyEditorWindows.FindSingle(view, TargetPageControl);
        if (page == IntPtr.Zero)
        {
            IntPtr tabButton = SafetyEditorWindows.FindSingle(view, TargetPageButton);
            if (tabButton == IntPtr.Zero)
                throw new InvalidOperationException($"The property pages of safety project '{projectName}' have no target-system page. Nothing was changed.");
            SafetyEditorWindows.PostClick(tabButton);
            page = SafetyEditorWindows.WaitFor(() => { IntPtr p = SafetyEditorWindows.FindSingle(view, TargetPageControl); return p == IntPtr.Zero ? null : (object)p; }, EditorStepTimeout) is IntPtr p2
                ? p2
                : throw new InvalidOperationException("The target-system page did not show. Nothing was changed.");
        }
        return page;
    }

    // The property-designer view of the safety project: WinForms control ApplicationDesignerView, text "AppDesigner+<name>".
    private static IntPtr FindDesignerView(IntPtr main, string projectName) =>
        SafetyEditorWindows.FindByControlName(main, DesignerView)
            .FirstOrDefault(v => string.Equals(SafetyEditorWindows.Text(v), "AppDesigner+" + projectName, StringComparison.Ordinal));

    private static AutomationElement? FindDesignerTab(IntPtr main, string projectName)
    {
        try
        {
            AutomationElement root = AutomationElement.FromHandle(main);
            foreach (AutomationElement tab in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)))
            {
                string n = tab.Current.Name;
                if (string.Equals(n, projectName, StringComparison.Ordinal) || string.Equals(n, projectName + "*", StringComparison.Ordinal))
                    return tab;
            }
        }
        catch (ElementNotAvailableException) { }
        return null;
    }

    private static void CloseDesignerTab(IntPtr main, string projectName)
    {
        try
        {
            if (FindDesignerTab(main, projectName) is not { } tab || tab.Current.Name.EndsWith('*')) return;
            if (tab.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "HideButton")) is { } close
                && close.GetCurrentPattern(InvokePattern.Pattern) is InvokePattern invoke)
                invoke.Invoke();
        }
        catch (ElementNotAvailableException) { /* closing is a courtesy */ }
        catch (InvalidOperationException ex) when (ComCall.NotBusy(ex)) { /* likewise */ }
    }

    private static IntPtr RequireControl(IntPtr root, string controlName, string what)
    {
        IntPtr h = SafetyEditorWindows.FindSingle(root, controlName);
        return h != IntPtr.Zero ? h : throw new InvalidOperationException($"The editor's {what} ({controlName}) was not found.");
    }

    // A new top-level window of the XAE process (other than the main window) for which accept holds.
    private static IntPtr? WaitForEditorDialog(IntPtr main, Func<IntPtr, bool> accept, TimeSpan? timeout = null)
    {
        uint pid = SafetyEditorWindows.ProcessOf(main);
        object? found = SafetyEditorWindows.WaitFor(() =>
        {
            foreach (var w in SafetyEditorWindows.TopWindows(pid))
                if (w.Handle != main && accept(w.Handle)) return (object)w.Handle;
            return null;
        }, timeout ?? EditorStepTimeout);
        return found is IntPtr h ? h : null;
    }

    // After a new I/O device the editor asks "Delete process image from previous target system?" (Yes/No message box
    // naming the previous device, live 4026.22). Answered only with the caller's explicit choice; any other box stays.
    // True once answered (or when there is nothing to answer); false while the question has not shown yet.
    private static bool AnswerPreviousImageQuestion(IntPtr main, SafetyTargetSystemInfo previous, bool? delete)
    {
        if (previous.ObjectId is null or 0 || delete is null || string.IsNullOrEmpty(previous.ObjectName)) return true;
        uint pid = SafetyEditorWindows.ProcessOf(main);
        var box = SafetyEditorWindows.TopWindows(pid).FirstOrDefault(w => w.Handle != main && w.ClassName == "#32770"
            && SafetyEditorWindows.DialogItem(w.Handle, IdYes) != IntPtr.Zero && SafetyEditorWindows.DialogItem(w.Handle, IdNo) != IntPtr.Zero
            && SafetyEditorWindows.ChildTexts(w.Handle).Any(t => t.Contains(previous.ObjectName, StringComparison.Ordinal)));
        if (box is null) return false;
        using var owned = OwnedXaeDialogs.Own(box.Handle);
        SafetyEditorWindows.PostClick(SafetyEditorWindows.DialogItem(box.Handle, delete.Value ? IdYes : IdNo));
        SafetyEditorWindows.WaitUntil(() => !SafetyEditorWindows.Exists(box.Handle), EditorStepTimeout);
        return true;
    }

    private const int IdYes = 6, IdNo = 7;

    // A message box the editor raised (target change confirmations and the like) is not answered here.
    private static void RefuseOnEditorQuestion(IntPtr main, string when)
    {
        uint pid = SafetyEditorWindows.ProcessOf(main);
        var box = SafetyEditorWindows.TopWindows(pid).FirstOrDefault(w => w.Handle != main && w.ClassName == "#32770");
        if (box is not null)
            throw new InvalidOperationException(
                $"The XAE shows the dialog '{box.Title}' {when}; it is left for a person to answer (twincat_xae_dialogs shows its text).");
    }

    // Selects the node for ioPath in a device dialog and presses OK; Cancel on any doubt.
    private static void PickInDialog(IntPtr dialog, IntPtr tree, IntPtr ok, IntPtr cancel, IReadOnlyList<string> ioPath)
    {
        using var owned = OwnedXaeDialogs.Own(dialog);
        try
        {
            if (tree == IntPtr.Zero || ok == IntPtr.Zero)
                throw new InvalidOperationException("the editor's dialog has no tree or no OK button");
            var items = SafetyEditorWindows.TreeItems(tree);
            SafetyDialogNode? node = SafetyProjectSetup.MatchDialogNode(items.Select(i => i.Node).ToList(), ioPath, out string? error);
            if (node is null) throw new InvalidOperationException(error);
            IntPtr handle = items.First(i => ReferenceEquals(i.Node, node)).Item;
            if (!SafetyEditorWindows.SelectTreeItem(tree, handle))
                throw new InvalidOperationException($"the dialog did not select '{node.Text}'");
            if (!SafetyEditorWindows.WaitUntil(() => SafetyEditorWindows.IsEnabled(ok), TimeSpan.FromSeconds(1.5)))
                throw new InvalidOperationException(
                    $"the dialog does not accept '{node.Text}' (OK stays disabled); choose the item the editor offers, e.g. the terminal's FSoE module");
        }
        catch
        {
            if (cancel != IntPtr.Zero) SafetyEditorWindows.PostClick(cancel);
            throw;
        }
        SafetyEditorWindows.PostClick(ok);
        if (!SafetyEditorWindows.WaitUntil(() => !SafetyEditorWindows.Exists(dialog), EditorStepTimeout))
            throw new InvalidOperationException("the editor's dialog did not close after OK; look at it in the XAE (twincat_xae_dialogs)");
    }

    // The Linking tab of the open alias-device editor: the I/O device box follows the linking-mode combo box,
    // the button that opens the channel dialog follows the box (live layout of 4026.22; labels are localized).
    private static (AutomationElement IoBox, AutomationElement MapButton) FindLinkingControls(IntPtr main, string aliasDevice)
    {
        AutomationElement root = AutomationElement.FromHandle(main);
        AutomationElement? view = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < EditorStepTimeout)
        {
            var views = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "SafeLinkingTabView"));
            if (views.Count == 1) { view = views[0]; break; }
            if (views.Count > 1)
                throw new InvalidOperationException($"{views.Count} alias-device editors show their Linking tab; close the others so that only '{aliasDevice}' is open. Nothing was changed.");
            SelectLinkingTab(root);
            Thread.Sleep(500);
        }
        if (view is null)
            throw new InvalidOperationException($"The editor of '{aliasDevice}' shows no Linking tab (is it a hardware alias device?). Nothing was changed.");

        var kids = new List<AutomationElement>();
        for (AutomationElement? c = TreeWalker.ControlViewWalker.GetFirstChild(view); c is not null; c = TreeWalker.ControlViewWalker.GetNextSibling(c))
            kids.Add(c);
        int combo = kids.FindIndex(k => k.Current.ControlType == ControlType.ComboBox);
        int box = combo < 0 ? -1 : kids.FindIndex(combo + 1, k => k.Current.ControlType == ControlType.Edit);
        int button = box < 0 ? -1 : kids.FindIndex(box + 1, k => k.Current.ControlType == ControlType.Button);
        if (button < 0)
            throw new InvalidOperationException($"The Linking tab of '{aliasDevice}' does not have the expected layout (linking mode, I/O device, button). Nothing was changed.");
        return (kids[box], kids[button]);
    }

    private static void SelectLinkingTab(AutomationElement root)
    {
        foreach (AutomationElement tab in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)))
        {
            if (!tab.Current.Name.EndsWith("LinkingTabViewModel", StringComparison.Ordinal)) continue;
            if (tab.GetCurrentPattern(SelectionItemPattern.Pattern) is SelectionItemPattern select) select.Select();
            return;
        }
    }

    private static string ValueOf(AutomationElement e) =>
        e.GetCurrentPattern(ValuePattern.Pattern) is ValuePattern v ? v.Current.Value ?? string.Empty : string.Empty;

    private static string DescribeTargetSystem(string name, string path, SafetyTargetSystemInfo t, string verb)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{verb} safety project '{name}' ({path}):");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Target system: {t.SubType ?? "(none)"} ({t.Type ?? "?"}){(t.IsExternal ? ", external I/O device" : string.Empty)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  I/O device: {(t.ObjectId is null or 0 ? "(not linked)" : $"{t.ObjectName ?? "?"} ObjectId {Fmt(t.ObjectId)}")}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  FSoE address: {t.FsoeAddress ?? "(none)"}  AmsNetId: {t.AmsNetId ?? "(none)"}  AmsPort: {t.AmsPort ?? "(none)"}");
        return sb.ToString();
    }

    private static string DescribeAlias(string alias, string path, SafetyHardwareAliasInfo a, string? ioPath, string verb)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{verb} '{alias}' ({path}):");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Type {a.Type?.ToString(CultureInfo.InvariantCulture) ?? "?"}/SubType {a.SubType?.ToString(CultureInfo.InvariantCulture) ?? "?"}, {a.ConnectionType ?? "?"}, linking mode {a.LinkingMode ?? "?"}, safe address {a.SafeAddress ?? "?"}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  I/O device: {(a.ObjectId is null or 0 ? "(not linked)" : $"{ioPath ?? "(not found in the I/O tree)"} ObjectId {Fmt(a.ObjectId)}")}");
        return sb.ToString();
    }
}
