namespace PtcXaeMcp.Tests.Fakes;

internal sealed partial class FakeTwinCatSession
{
    // ---- plc-project-lifecycle ----
    /// <summary>Children of TIPC.</summary>
    public List<string> PlcProjects { get; } = ["FakePlc"];
    public Exception? CreatePlcProjectChildThrows { get; set; }
    /// <summary>With <see cref="CreatePlcProjectChildThrows"/>: the directory in which the failed call leaves &lt;name&gt;\&lt;name&gt;.plcproj.</summary>
    public string? CreatePlcProjectChildLeavesFolderIn { get; set; }
    /// <summary>With <see cref="CreatePlcProjectChildThrows"/>: the project lands under TIPC before the call throws.</summary>
    public bool CreatePlcProjectChildCreatesAnyway { get; set; }
    /// <summary>With <see cref="CreatePlcProjectChildThrows"/>: TIPC cannot be read afterwards (the XAE is gone).</summary>
    public bool CreatePlcProjectChildKillsXae { get; set; }
    private bool _tipcGone;
    public Exception? ExportPlcProjectThrows { get; set; }
    public Exception? SaveSolutionArchiveThrows { get; set; }
    public Exception? OpenSolutionArchiveThrows { get; set; }

    /// <summary>What CreatePlcProjectChild adds (null = the name passed, or the file name for an empty name).</summary>
    public string? CreatedChildName { get; set; }

    public IReadOnlyList<string> ListPlcProjectNames()
    {
        CallLog.Add("ListPlcProjectNames()");
        if (_tipcGone) throw new InvalidOperationException("The RPC server is unavailable.");
        return PlcProjects.ToList();
    }

    public string CreatePlcProjectChild(string name, int subType, string source, bool vInfoNull)
    {
        CallLog.Add($"CreatePlcProjectChild({name},{subType},{source},vInfoNull={vInfoNull})");
        if (CreatePlcProjectChildThrows is not null)
        {
            // Like the 4024 XAE ("Cannot insert project"): the template is copied before the insert fails.
            if (CreatePlcProjectChildLeavesFolderIn is { } dir)
            {
                Directory.CreateDirectory(Path.Combine(dir, name));
                File.WriteAllText(Path.Combine(dir, name, name + ".plcproj"), "<Project/>");
            }
            // Like the 4026 XAE (live 2026-12-04): "Project file … already exist" although the project was created.
            if (CreatePlcProjectChildCreatesAnyway) PlcProjects.Add(name);
            _tipcGone = CreatePlcProjectChildKillsXae;
            throw CreatePlcProjectChildThrows;
        }
        string created = CreatedChildName ?? (name.Length > 0 ? name : Path.GetFileNameWithoutExtension(source));
        if (!NoOpMutations.Contains(nameof(CreatePlcProjectChild))) PlcProjects.Add(created);
        return created;
    }

    public void ExportPlcProject(string plcProjectName, string tpzipPath)
    {
        CallLog.Add($"ExportPlcProject({plcProjectName},{tpzipPath})");
        if (ExportPlcProjectThrows is not null) throw ExportPlcProjectThrows;
        if (!NoOpMutations.Contains(nameof(ExportPlcProject))) File.WriteAllText(tpzipPath, "tpzip");
    }

    public void SaveSolutionArchive(string tszipPath)
    {
        CallLog.Add($"SaveSolutionArchive({tszipPath})");
        if (SaveSolutionArchiveThrows is not null) throw SaveSolutionArchiveThrows;
        if (!NoOpMutations.Contains(nameof(SaveSolutionArchive))) File.WriteAllText(tszipPath, "tszip");
    }

    public string OpenSolutionArchive(string tszipPath, string destDir, string name)
    {
        CallLog.Add($"OpenSolutionArchive({tszipPath},{destDir},{name})");
        if (OpenSolutionArchiveThrows is not null) throw OpenSolutionArchiveThrows;
        if (NoOpMutations.Contains(nameof(OpenSolutionArchive))) return string.Empty;
        Directory.CreateDirectory(destDir);
        string sln = Path.Combine(destDir, name + ".sln");
        File.WriteAllText(sln, "sln");
        SolutionOpen = true;
        ActiveSlnPath = sln;
        return sln;
    }

    public Exception? CreateSolutionThrows { get; set; }

    public string CreateSolution(string destDir, string name, string templatePath)
    {
        CallLog.Add($"CreateSolution({destDir},{name},{templatePath})");
        // Like the 4024 XAE: Solution.Create opens an unnamed solution, then AddFromTemplate fails on a missing destDir.
        if (!Directory.Exists(destDir))
        {
            SolutionOpen = true;
            ActiveSlnPath = null;
            throw new InvalidOperationException($"dte.Solution.AddFromTemplate(…, '{Path.Combine(destDir, name)}', '{name}') failed: DirectoryNotFoundException");
        }
        if (CreateSolutionThrows is not null)
        {
            SolutionOpen = true;
            ActiveSlnPath = null;
            File.WriteAllText(Path.Combine(destDir, name + ".partial"), "x");
            throw CreateSolutionThrows;
        }
        if (NoOpMutations.Contains(nameof(CreateSolution))) return string.Empty;
        string projectDir = Path.Combine(destDir, name);
        Directory.CreateDirectory(projectDir);
        File.WriteAllText(Path.Combine(projectDir, name + ".tsproj"), "<TcSmProject><Project/></TcSmProject>");
        string sln = Path.Combine(destDir, name + ".sln");
        File.WriteAllText(sln, "sln");
        SolutionOpen = true;
        ActiveSlnPath = sln;
        return sln;
    }
}
