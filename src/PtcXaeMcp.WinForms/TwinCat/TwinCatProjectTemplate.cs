namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Issue #81: the installed template a new TwinCAT project is made from (<c>File &gt; New &gt; TwinCAT Project</c>):
/// <c>&lt;install dir&gt;\Components\Base\PrjTemplate\TwinCAT Project.tsproj</c>. TwinCAT 4026 installs under
/// <c>C:\Program Files (x86)\Beckhoff\TwinCAT\3.1</c>, 4024 under <c>C:\TwinCAT\3.1</c>; the registry install dir
/// (<see cref="TwinCatPaths.GetInstallDir"/>) comes first, the two defaults follow. Pure apart from the file check.
/// </summary>
internal static class TwinCatProjectTemplate
{
    internal const string RelativePath = @"Components\Base\PrjTemplate\TwinCAT Project.tsproj";

    /// <summary>Where the template may lie, most likely first, without duplicates.</summary>
    internal static IReadOnlyList<string> Candidates(string? installDir, string programFilesX86, string systemDrive)
    {
        var dirs = new List<string>();
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            string full = Path.TrimEndingDirectorySeparator(dir.Trim());
            if (!dirs.Contains(full, StringComparer.OrdinalIgnoreCase)) dirs.Add(full);
        }
        Add(installDir);
        Add(Path.Combine(programFilesX86, "Beckhoff", "TwinCAT", "3.1"));
        Add(Path.Combine(systemDrive, "TwinCAT", "3.1"));
        return dirs.Select(d => Path.Combine(d, RelativePath)).ToList();
    }

    internal static IReadOnlyList<string> Candidates() =>
        Candidates(TwinCatPaths.GetInstallDir(),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\");

    /// <summary>The first candidate that exists, or null.</summary>
    internal static string? Find(IEnumerable<string> candidates, Func<string, bool> exists) =>
        candidates.FirstOrDefault(exists);
}
