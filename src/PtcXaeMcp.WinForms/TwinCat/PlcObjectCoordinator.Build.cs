namespace PtcXaeMcp.WinForms.TwinCat;

// twincat_plc_exclude_from_build. The flag is read from the .plcproj; how it is written is the session's business
// (ITwinCatSession.WritePlcExcludeFromBuild).
internal sealed partial class PlcObjectCoordinator
{
    private const string ExcludeTool = "twincat_plc_exclude_from_build";

    // The kinds twincat_plc_create can exclude right away.
    private static readonly string[] ExcludableOnCreate = [PlcKind.Pou, PlcKind.Dut, PlcKind.Gvl, PlcKind.Interface];

    /// <param name="exclude">Null only reads.</param>
    public string ExcludeFromBuild(string path, string kind, bool? exclude = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return "[Error] path is required.";
        string? err = ParseKindAndSubtype(kind, null, "exclude_from_build", out string k, out _);
        if (err is not null) return err;
        if (k == PlcKind.Member)
            return $"[Error] A MEMBER has no file of its own, so it cannot be excluded from build by {ExcludeTool}; exclude its POU. Nothing was changed.";
        if (k == PlcKind.Folder)
            return $"[Error] FOLDERs are not supported by {ExcludeTool}: exclude the elements in it one by one. Nothing was changed.";
        if (k == PlcKind.TaskRef)
            return $"[Error] kind TASKREF has no file of its own and is not supported by {ExcludeTool}. Nothing was changed.";
        path = path.Trim();

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        var (probeError, target) = ProbeKind(path, k);
        if (probeError is not null) return probeError;

        // The .plcproj holds what was last saved; a new element gets its item only with a save.
        if (exclude is not null)
        {
            try { session.SaveAll(); }
            catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)) + " Nothing was changed."; }
        }

        var (locateError, plcproj, item) = LocateCompileItem(path, target!.Value.Entry);
        if (locateError is not null) return locateError;
        if (exclude is not bool wanted)
            return $"ExcludeFromBuild of {k} '{path}': {Text(item!.Excluded)} (as saved in {plcproj}).";
        if (item!.Excluded == wanted)
            return $"ExcludeFromBuild of {k} '{path}' is already {Text(wanted)} ({plcproj}). Nothing was changed.";

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        try { session.WritePlcExcludeFromBuild(path, plcproj!, item.Include, wanted); }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.Describe(ex)) +
                   $" Check the solution state (twincat_get_active_project) and read the flag again ({ExcludeTool} without exclude).";
        }

        var (readError, _, after) = LocateCompileItem(path, target.Value.Entry);
        if (readError is not null) return $"{readError} (after writing ExcludeFromBuild={Text(wanted)})";
        if (after!.Excluded != wanted)
            return $"[Error] ExcludeFromBuild of '{path}' reads back {Text(after.Excluded)} after the solution was reopened, not {Text(wanted)} ({plcproj}).";
        bool present;
        try { present = session.ProbePlcNode(path).Exists; }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)) + $" ({plcproj} holds ExcludeFromBuild={Text(wanted)})"; }
        if (!present) return $"[Error] '{path}' does not resolve in the reopened project; check the tree (twincat_plc_list) and {plcproj}.";

        return $"Set ExcludeFromBuild of {k} '{path}' to {Text(wanted)} (read back from {plcproj}). The solution was saved, closed and reopened.";
    }

    private static string Text(bool value) => value ? "true" : "false";

    private (string? Error, string? Plcproj, PlcCompileItem? Item) LocateCompileItem(string path, PlcCatalogEntry entry)
    {
        string[] segments = path.Split('^');
        if (segments.Length < 4) return ($"[Error] '{path}' is not an element inside a PLC project.", null, null);
        string? sln = session.ActiveSolutionPath();
        var projects = string.IsNullOrEmpty(sln) ? [] : PlcSourceFiles.DeclaredPlcProjects(sln)
            .Where(p => string.Equals(p.PlcName, segments[1], StringComparison.OrdinalIgnoreCase)).ToList();
        if (projects.Count != 1)
            return ($"[Error] The solution declares {(projects.Count == 0 ? "no" : "more than one")} .plcproj for PLC '{segments[1]}'. Nothing was changed.", null, null);

        string plcproj = projects[0].PlcprojPath;
        string? extension = entry.Kind switch
        {
            PlcKind.Pou => ".TcPOU", PlcKind.Gvl => ".TcGVL", PlcKind.Dut => ".TcDUT", PlcKind.Interface => ".TcIO", _ => null,
        };
        try
        {
            var item = PlcCompileItems.Find(File.ReadAllText(plcproj), string.Join('\\', segments[3..]), extension);
            return item is null
                ? ($"[Error] {plcproj} has no Compile item for '{path}' (an element that was never saved gets one with twincat_save_project). Nothing was changed.", null, null)
                : (null, plcproj, item);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ($"[Error] {plcproj} could not be read: {ex.Message}", null, null);
        }
    }

    // Best effort, for warnings: whether the saved .plcproj lists the element as excluded.
    private bool WasExcluded(string path, string kind)
    {
        if (!ExcludableOnCreate.Contains(kind)) return false;
        try
        {
            string[] segments = path.Split('^');
            return segments.Length >= 4 && PlcCompileItems.IsExcludedObject(session.ActiveSolutionPath(), segments[1], segments[^1]);
        }
        catch (Exception ex) when (!ComCall.IsBusy(ex)) { return false; }
    }
}
