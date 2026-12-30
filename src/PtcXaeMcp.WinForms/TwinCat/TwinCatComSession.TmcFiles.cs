namespace PtcXaeMcp.WinForms.TwinCat;

// An AdditionalTmcFile entry is written into the .tsproj while the solution is closed. Whether the Automation Interface can
// add one is not known; AddTypeSystemTmcFile is the one place to change if it can.
internal sealed partial class TwinCatComSession
{
    public void AddTypeSystemTmcFile(string tsprojPath, string name, string file)
    {
        string sln = ActiveSolutionPath() ?? throw new InvalidOperationException("No solution is open.");
        int plcCount = ComBusyRetry.Run(() => EnumeratePlcSourceProjects(GetActiveTcDte()).Count, OpenTimeout);
        SaveAll();

        TsprojTmcFiles.RewriteClosed(tsprojPath, xml => TsprojTmcFiles.Add(xml, name, file),
            close: () =>
            {
                // COM references of the open solution go before the close (see EditFilesWithSolutionClosed).
                GC.Collect();
                GC.WaitForPendingFinalizers();
                CloseSolution(saveFirst: false);
                if (HasOpenSolution()) throw new InvalidOperationException("The solution did not close; no file was changed.");
            },
            open: () =>
            {
                OpenSolution(sln);
                AfterMutation<object?>(() => { RequireSystemManager(GetActiveTcDte()); return null; });
                WaitForPlcProjects(plcCount);
            });
    }
}
