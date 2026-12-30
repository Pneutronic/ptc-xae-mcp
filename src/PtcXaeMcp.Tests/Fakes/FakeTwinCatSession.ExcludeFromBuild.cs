using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests.Fakes;

internal sealed partial class FakeTwinCatSession
{
    public Exception? WritePlcExcludeFromBuildThrows { get; set; }

    public void WritePlcExcludeFromBuild(string treePath, string plcprojPath, string include, bool exclude)
    {
        CallLog.Add($"WritePlcExcludeFromBuild({treePath},{include},{exclude})");
        if (WritePlcExcludeFromBuildThrows is not null) throw WritePlcExcludeFromBuildThrows;
        if (!NoOpMutations.Contains(nameof(WritePlcExcludeFromBuild)))
            PlcCompileItems.ApplyEdits([new SolutionFileEdit(plcprojPath, current => PlcCompileItems.SetExcluded(current!, include, exclude))]);
    }
}
