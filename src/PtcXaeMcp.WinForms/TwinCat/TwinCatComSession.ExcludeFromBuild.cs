namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    // Edits the .plcproj with the solution closed. The tree path is for a route through the Automation Interface.
    public void WritePlcExcludeFromBuild(string treePath, string plcprojPath, string include, bool exclude) =>
        EditFilesWithSolutionClosed(
        [
            new SolutionFileEdit(plcprojPath, current => current is null
                ? throw new InvalidOperationException($"{plcprojPath} does not exist.")
                : PlcCompileItems.SetExcluded(current, include, exclude)),
        ]);
}
