namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The youngest build product below the given directories (a solution's <see cref="PlcSourceFiles.SearchDirectories"/>
/// or one project's <see cref="PlcSourceFiles.BuildDirectories"/>).
/// .compileinfo is rewritten on every successful translation; .app and .tmc are reported only when no .compileinfo
/// exists. File system only, no COM.
/// </summary>
internal static class CompileArtifacts
{
    private static readonly string[] Patterns = ["*.compileinfo", "*.app", "*.tmc"];

    public static BuildArtifactInfo? FindNewest(IEnumerable<string> directories, DateTime nowUtc)
    {
        var dirs = directories.ToList();
        foreach (string pattern in Patterns)
        {
            FileInfo? newest = null;
            foreach (string dir in dirs)
            {
                try
                {
                    foreach (string f in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories))
                    {
                        var fi = new FileInfo(f);
                        if (newest is null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = fi;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* an unreadable directory is skipped */ }
            }
            if (newest is not null)
                return new BuildArtifactInfo(newest.FullName, newest.LastWriteTimeUtc, (nowUtc - newest.LastWriteTimeUtc).TotalSeconds);
        }
        return null;
    }
}
