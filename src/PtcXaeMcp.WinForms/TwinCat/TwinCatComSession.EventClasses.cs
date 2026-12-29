using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PtcXaeMcp.WinForms.TwinCat;

// ---- event-classes ---------------------------------------------------------------------------
//
// EventLogger event classes live in the TwinCAT type system (ITcSysManager.GetTypeSystem(), Infosys TE1000
// "ITcTypeSystem"); there is no tree item for it. Found live on 4026.22 (2026-11-06):
//   * CreateType(xml) with <Name PersistentType="true"> marks the .tsproj dirty and Save writes the class into
//     <TcSmProject><DataTypes>; without the flag the type is gone after save + reopen (only referenced types are saved).
//   * foreach over the type system (_NewEnum) is reliable; Type(n) returned a different count from call to call.
//   * LookupType/DeleteType take the type library's GUID record by value, which late binding cannot pass
//     (E_INVALIDARG for a string, a Guid and a hand-built VT_RECORD). The dual interface called through its vtable works.
//   * ITcTypeInstance.ImportXml appends EventIds instead of replacing them — an update is DeleteType + CreateType with
//     the same GUID; the PLC's global types follow at once (TC_EVENTS.<class>.<new event> compiles).
//   * "Add Global Data Type" (PLC project > Add) writes <plc>\ExternalTypes.tmc (TcModuleClass/DataTypes with a copy of
//     the DataType) and <None Include="ExternalTypes.tmc"> in the .plcproj; the tree then shows ExternalTypes.tmc (653)
//     with Global.ST_<class> (651). CreateChild(651/652/653) and ConsumeXml on that node are refused, so the pin is
//     written as files while the solution is closed and the XAE reads it on reopen.
internal sealed partial class TwinCatComSession
{
    /// <summary>ITcTypeSystem as its dual interface: the GUID parameters only arrive through the vtable.</summary>
    [ComImport, Guid("fd56539d-c78a-4a22-9a69-1a7ba9e59e19"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITcTypeSystemVtable
    {
        [DispId(-4)] object NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
        [DispId(1)] int TypeCount { get; }
        [DispId(2)] [return: MarshalAs(UnmanagedType.IDispatch)] object TypeAt(int n);
        [DispId(3)] [return: MarshalAs(UnmanagedType.IDispatch)] object LookupType(Guid guid);
        [DispId(4)] [return: MarshalAs(UnmanagedType.IDispatch)] object CreateType([MarshalAs(UnmanagedType.BStr)] string xml);
        [DispId(5)] void DeleteType(Guid guid);
    }

    private const int ItemTypeTmcDescription = 653;
    private static readonly TimeSpan ReopenSettle = TimeSpan.FromSeconds(120);

    public IReadOnlyList<string> ReadEventClassXml() => ComBusyRetry.Run<IReadOnlyList<string>>(() =>
    {
        object typeSystem = RequireTypeSystem();
        var found = new List<string>();
        foreach (object type in TypesOf(typeSystem))
        {
            string xml = ExportXml(type);
            if (xml.Contains("<EventId>", StringComparison.Ordinal)) found.Add(xml);
        }
        return found;
    }, OpenTimeout);

    // Each COM step is its own retry scope: a busy read-back must not replay the CreateType before it.
    public string CreateTypeSystemType(string name, string dataTypeXml)
    {
        ComBusyRetry.Run(() =>
        {
            object typeSystem = RequireTypeSystem();
            try { _ = ((dynamic)typeSystem).CreateType(dataTypeXml); }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"ITcTypeSystem.CreateType refused the type '{name}': {ex.Message}", ex);
            }
        }, OpenTimeout);
        return ReadBackWritten(name, guid: null);
    }

    public string ReplaceTypeSystemType(string guid, string name, string dataTypeXml, string previousXml)
    {
        if (!Guid.TryParse(guid, out Guid id))
            throw new InvalidOperationException($"'{guid}' is no GUID.");
        ComBusyRetry.Run(() =>
        {
            try { ((ITcTypeSystemVtable)RequireTypeSystem()).DeleteType(id); }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"ITcTypeSystem.DeleteType({guid}) failed, nothing was changed: {ex.Message}", ex);
            }
        }, OpenTimeout);
        bool refused = false;
        try
        {
            ComBusyRetry.Run(() =>
            {
                var vtable = (ITcTypeSystemVtable)RequireTypeSystem();
                try { _ = vtable.CreateType(dataTypeXml); }
                catch (Exception ex) when (ComCall.NotBusy(ex))
                {
                    string restored;
                    try { _ = vtable.CreateType(previousXml); restored = "the previous definition was created again"; }
                    catch (Exception again) when (ComCall.NotBusy(again))
                    {
                        restored = $"restoring the previous definition failed too ({again.Message}) — close the solution without saving";
                    }
                    refused = true;
                    throw new InvalidOperationException($"ITcTypeSystem.CreateType refused the new definition of '{name}' ({ex.Message}); {restored}.", ex);
                }
            }, OpenTimeout);
        }
        catch (Exception ex) when (!refused)
        {
            // The XAE stayed busy (or went away) between the two calls: the old type is gone, the new one may not exist.
            throw new InvalidOperationException(
                $"'{name}' was deleted from the type system, but creating it again did not finish ({ex.Message}) — close the solution without saving.", ex);
        }
        return ReadBackWritten(name, guid);
    }

    // CreateType has run: whatever goes wrong now, the type system already holds what was written.
    private static string ReadBackWritten(string name, string? guid)
    {
        try { return ComBusyRetry.Run(() => ReadBackType(name, guid), OpenTimeout); }
        catch (Exception ex)
        {
            throw new TypeSystemWrittenException($"CreateType ran, but '{name}' could not be read back: {ex.Message}", ex);
        }
    }

    public IReadOnlyList<string> ReadTypeSystemXml() => ComBusyRetry.Run<IReadOnlyList<string>>(() =>
    {
        object typeSystem = RequireTypeSystem();
        var found = new List<string>();
        foreach (object type in TypesOf(typeSystem))
        {
            string xml = ExportXml(type);
            if (xml.Length > 0) found.Add(xml);
        }
        return found;
    }, OpenTimeout);

    public IReadOnlyList<PlcExternalTypesInfo> ReadPlcExternalTypes(bool withPlcObjects = false) => ComBusyRetry.Run<IReadOnlyList<PlcExternalTypesInfo>>(() =>
    {
        dynamic dte = GetActiveTcDte();
        object sysMan = RequireSystemManager(dte);
        var result = new List<PlcExternalTypesInfo>();
        foreach (var project in EnumeratePlcSourceProjects(dte))
        {
            object? plcNode = LookupTreeItemDirect(sysMan, project.Path);
            string plcXml = plcNode is null ? string.Empty : ComCall.ReadProp(() => (string?)((dynamic)plcNode).ProduceXml(false) ?? string.Empty, string.Empty);
            var match = Regex.Match(plcXml, "<ProjectPath>([^<]+)</ProjectPath>");
            if (!match.Success) continue; // a referenced stand-alone PLC: no .plcproj of its own here

            var pinned = new List<string>();
            foreach (object child in Children(project.Nested))
            {
                if (ItemTypeOf(child) != ItemTypeTmcDescription) continue;
                if (!string.Equals(NameOf(child), EventClassXml.ExternalTypesFile, StringComparison.OrdinalIgnoreCase)) continue;
                pinned.AddRange(NamesOf(Children(child)));
            }

            string plcproj = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value.Trim());
            string tmcPath = Path.Combine(Path.GetDirectoryName(plcproj) ?? string.Empty, EventClassXml.ExternalTypesFile);
            string? tmc = File.Exists(tmcPath) ? File.ReadAllText(tmcPath) : null;
            List<PlcTypeObject>? objects = null;
            if (withPlcObjects)
            {
                objects = new List<PlcTypeObject>();
                CollectPlcTypeObjects(project.Nested, objects, depth: 0);
            }
            result.Add(new PlcExternalTypesInfo(project.Name, plcproj, pinned, tmc, objects));
        }
        return result;
    }, OpenTimeout);

    // DUTs, POUs and interfaces below the PLC project node, through its folders (their names are PLC types).
    private static void CollectPlcTypeObjects(object parent, List<PlcTypeObject> sink, int depth)
    {
        if (depth > 12) return;
        foreach (object child in Children(parent))
        {
            int itemType = ItemTypeOf(child);
            string? kind = PlcCodeClassification.PouKindOf(itemType);
            if (kind is PouKind.Dut or PouKind.Pou or PouKind.Interface)
            {
                string name = NameOf(child);
                string path = ComCall.ReadProp(() => (string?)((dynamic)child).PathName ?? name, name);
                sink.Add(new PlcTypeObject(name, kind, path));
            }
            else if (kind == PouKind.Folder)
                CollectPlcTypeObjects(child, sink, depth + 1);
        }
    }

    /// <summary>
    /// Save + close the solution, rewrite the files, reopen and wait until the PLC projects are back. The reopen runs even
    /// when an edit fails. COM references of the open solution are collected before the close: an RCW released after it
    /// shows the XAE's modal "System Manager already disposed!".
    /// </summary>
    public void EditFilesWithSolutionClosed(IReadOnlyList<SolutionFileEdit> edits)
    {
        string sln = ActiveSolutionPath() ?? throw new InvalidOperationException("No solution is open.");
        int plcCount = ComBusyRetry.Run(() => EnumeratePlcSourceProjects(GetActiveTcDte()).Count, OpenTimeout);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var close = CloseSolution(saveFirst: true);
        if (HasOpenSolution())
            throw new InvalidOperationException(
                "The solution did not close" + (close.SavePrompt is null ? "" : $" (save prompt: {close.SavePrompt})") + "; no file was changed.");
        try
        {
            var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            foreach (var edit in edits)
            {
                string? current = File.Exists(edit.Path) ? File.ReadAllText(edit.Path) : null;
                string next = edit.Transform(current);
                if (current is not null && string.Equals(current, next, StringComparison.Ordinal)) continue;
                File.WriteAllText(edit.Path, next, utf8Bom);
            }
        }
        finally
        {
            OpenSolution(sln);
            WaitForPlcProjects(plcCount);
        }
    }

    private static void WaitForPlcProjects(int expected)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            int count = 0;
            try { count = ComBusyRetry.Run(() => EnumeratePlcSourceProjects(GetActiveTcDte()).Count, ProbeTimeout); }
            catch (Exception ex) when (ComCall.NotBusy(ex)) { /* still loading */ }
            if (count >= expected) return;
            if (sw.Elapsed >= ReopenSettle)
                throw new InvalidOperationException(
                    $"The solution was reopened but only {count} of {expected} PLC project(s) loaded within {ReopenSettle.TotalSeconds:F0} s.");
            Thread.Sleep(1000);
        }
    }

    private static object RequireTypeSystem()
    {
        dynamic dte = GetActiveTcDte();
        object sysMan = RequireSystemManager(dte);
        object? typeSystem;
        try { typeSystem = ((dynamic)sysMan).GetTypeSystem(); }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException($"ITcSysManager.GetTypeSystem failed: {ex.Message}", ex);
        }
        return typeSystem ?? throw new InvalidOperationException("ITcSysManager.GetTypeSystem returned nothing.");
    }

    // Seen live with a project that has a visualization manager (its libraries add many types): now and then the type
    // system refuses the IDispatch enumerator (E_NOINTERFACE for DISPID_NEWENUM) right after the solution was opened.
    // The dual interface's NewEnum (through the vtable) is tried then, and both for a few seconds.
    private static readonly TimeSpan TypeEnumSettle = TimeSpan.FromSeconds(20);

    private static List<object> TypesOf(object typeSystem)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var types = new List<object>();
            if (typeSystem is IEnumerable sequence)
            {
                foreach (object? t in sequence)
                    if (t is not null) types.Add(t);
                return types;
            }
            if (TryEnumerateThroughVtable(typeSystem, types)) return types;
            if (sw.Elapsed >= TypeEnumSettle)
                throw new InvalidOperationException("The type system cannot be enumerated (_NewEnum).");
            Thread.Sleep(500);
        }
    }

    private static bool TryEnumerateThroughVtable(object typeSystem, List<object> types)
    {
        try
        {
            if (((ITcTypeSystemVtable)typeSystem).NewEnum is not System.Runtime.InteropServices.ComTypes.IEnumVARIANT e) return false;
            var item = new object[1];
            while (e.Next(1, item, IntPtr.Zero) == 0)
                if (item[0] is not null) types.Add(item[0]);
            return true;
        }
        catch (Exception ex) when (ex is InvalidCastException || ComCall.NotBusy(ex))
        {
            types.Clear();
            return false;
        }
    }

    private static string ExportXml(object type) =>
        ComCall.ReadProp(() => (string?)((dynamic)type).ExportXml(false) ?? string.Empty, string.Empty);

    // The type just written, from a fresh enumeration (not the instance CreateType returned). A function block of the PLC
    // may carry the same name as an event class, so the name alone does not identify it.
    private static string ReadBackType(string name, string? guid)
    {
        object typeSystem = RequireTypeSystem();
        var sameName = new List<string>();
        foreach (object type in TypesOf(typeSystem))
        {
            string typeName = ComCall.ReadProp(() => (string?)((dynamic)type).Name ?? string.Empty, string.Empty);
            if (string.Equals(typeName, name, StringComparison.OrdinalIgnoreCase)) sameName.Add(ExportXml(type));
        }
        return EventClassXml.SelectReadBack(sameName, guid)
               ?? throw new InvalidOperationException($"The type '{name}'{(guid is null ? "" : $" {guid}")} is not in the type system after the call.");
    }
}
