using System.Globalization;
using System.Text;

namespace PtcXaeMcp.WinForms.TwinCat;

// twincat_plc_static_analysis: runs the PLC Static Analysis (TE1200) through the Automation Interface and reports the
// findings compactly — rule, level, file, line, message — instead of an Error List dump. The results come from the
// SARIF export (TwinCAT >= 3.1.4026.20); a stale SARIF of an earlier run is deleted first so it can never be read as
// this run's result. When the XAE writes no SARIF, the Error List's SA entries are reported and the reason is named.
internal sealed class StaticAnalysisCoordinator(ITwinCatSession session, string? reportDirectory = null)
{
    /// <summary>Findings per page: default 100, at most 1000.</summary>
    internal static readonly Mcp.McpLimit Page = new(100, 1000);
    private static readonly string[] Levels = ["error", "warning", "note"];

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ptc-xae-mcp", "static-analysis");

    /// <summary>
    /// The report file of one solution: its name plus a short hash of its full path, so that two copies of the same
    /// project (same name, other folder) never read each other's report (#96). Pure — unit-tested.
    /// </summary>
    internal static string ReportPath(string directory, string? solutionPath)
    {
        if (string.IsNullOrWhiteSpace(solutionPath))
            return Path.Combine(directory, "project.static-analysis.sarif.json");
        string full;
        try { full = Path.GetFullPath(solutionPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { full = solutionPath; }
        byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant()));
        string key = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        return Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(solutionPath)}-{key}.static-analysis.sarif.json");
    }

    public string Run(bool checkAll = true, string? settingsFile = null, string minLevel = "warning", int? limit = null, int offset = 0)
    {
        string level = (minLevel ?? "").Trim().ToLowerInvariant();
        if (!Levels.Contains(level)) return $"[Error] Unknown minLevel '{minLevel}'. Expected error, warning or note.";
        if (Mcp.McpPaging.Validate(limit, offset) is { } invalid) return invalid;

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        string? sln = session.ActiveSolutionPath();
        string? solutionDir = string.IsNullOrWhiteSpace(sln) ? null : Path.GetDirectoryName(sln);
        string dir = reportDirectory ?? DefaultDirectory;
        string sarifPath = ReportPath(dir, sln);
        try
        {
            Directory.CreateDirectory(dir);
            if (File.Exists(sarifPath)) File.Delete(sarifPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"[Error] The report file '{sarifPath}' could not be prepared: {ex.Message}";
        }

        StaticAnalysisRun run;
        try { run = session.RunStaticAnalysis(checkAll, settingsFile, sarifPath); }
        catch (Exception ex) when (ComCall.IsBusy(ex)) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        catch (Exception ex) { return $"[Error] The static analysis could not run: {ex.Message}"; }

        IReadOnlyList<StaticAnalysisFinding> findings;
        string source;
        if (run.SarifExported && File.Exists(sarifPath))
        {
            try { findings = SarifReader.Parse(File.ReadAllText(sarifPath), solutionDir); }
            catch (FormatException ex) { return $"[Error] {ex.Message} ({sarifPath})"; }
            source = $"SARIF {sarifPath}";
        }
        else
        {
            // Without SARIF only the Error List tells the result, and on 4024 RunStaticAnalysis returns at once without a
            // compile of its own: after twincat_clear_error_list a project with compile errors read as "clean". So compile
            // first with Check all objects (it clears the Error List and compiles every object); errors there end the run.
            // Check all objects also removes the SA entries of the run above, so the analysis runs once more afterwards.
            // Only for an XAE without ExportToSarif (4024, 4026 below .20): a 4026.20+ whose export failed keeps the
            // earlier behaviour unchanged.
            if (run.ExportNotOffered && CompileFirst(run, checkAll, settingsFile, sarifPath) is { } refused) return refused;

            IReadOnlyList<BuildError> errorList;
            try { errorList = session.GetErrorList(); }
            catch (Exception ex) when (ComCall.IsBusy(ex)) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
            catch (Exception ex) { return $"[Error] No SARIF ({run.SarifNote ?? "not written"}) and the Error List could not be read: {ex.Message}"; }

            // The analysis only runs on a project that compiles. Compiler errors in the Error List mean it did not run,
            // so "no findings" would be a false "clean" (issue #85).
            var compileErrors = SarifReader.CompileErrors(errorList);
            if (compileErrors.Count > 0) return CompileErrorsRefusal(compileErrors, "the Error List holds");

            findings = SarifReader.FromErrorList(errorList, solutionDir);
            source = (run.ExportNotOffered ? "the Error List after check all objects compiled without errors" : "the Error List") +
                     $" (no SARIF: {run.SarifNote ?? "the XAE wrote no file"})";
            // Keep the result as a report as well, so twincat_release_check can judge it on XAEs without ExportToSarif (issue #79).
            try
            {
                File.WriteAllText(sarifPath, SarifReader.Write(findings));
                source += $"; saved as {sarifPath}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                source += $"; the report could not be saved: {ex.Message}";
            }
        }

        string scope = checkAll ? "check all objects" : "objects in use";
        if (findings.Count == 0) return $"Static analysis ({scope}): no findings — clean. Read from {source}.";

        int Count(string l) => findings.Count(f => f.Level == l);
        string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"Static analysis ({scope}): {Plural(Count("error"), "error")}, {Plural(Count("warning"), "warning")}, {Plural(Count("note"), "note")} — read from {source}.");
        var rules = findings.GroupBy(f => f.RuleId.Length == 0 ? "(no rule)" : f.RuleId)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(10)
            .Select(g => $"{g.Key} ×{g.Count()}");
        sb.Append("\nRules: ").Append(string.Join(", ", rules));

        int rank = Array.IndexOf(Levels, level);
        var shown = findings.Where(f => Array.IndexOf(Levels, f.Level) <= rank).ToList();
        var page = Mcp.McpPaging.Apply(shown, limit, offset, Page);
        foreach (var f in page.Items)
            sb.Append(CultureInfo.InvariantCulture, $"\n  [{f.Level}] {f.RuleId}{Location(f)} — {f.Message}");

        if (shown.Count == 0) sb.Append(CultureInfo.InvariantCulture, $"\nNo findings at minLevel {level}.");
        else if (page.Returned == 0) sb.Append(CultureInfo.InvariantCulture, $"\noffset {offset} is past the last of {shown.Count} findings (minLevel {level}).");
        else sb.Append(CultureInfo.InvariantCulture, $"\nShowing {page.Offset + 1}–{page.Offset + page.Returned} of {shown.Count} (minLevel {level}).");
        sb.Append('\n').Append(page.Footer());
        return sb.ToString();
    }

    // Check all objects, then the analysis again; null when both ran and the Error List can be read, else the refusal.
    private string? CompileFirst(StaticAnalysisRun run, bool checkAll, string? settingsFile, string sarifPath)
    {
        BuildResult compile;
        try { compile = session.CheckAllPlcObjects(null, bringToFront: false); }
        catch (Exception ex) when (ComCall.IsBusy(ex)) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        catch (Exception ex) { return $"[Error] No SARIF ({run.SarifNote ?? "not written"}) and the compile check before the Error List could not run: {ex.Message}. No report was written."; }

        var checkErrors = SarifReader.CompileErrors(compile.Errors);
        if (checkErrors.Count > 0) return CompileErrorsRefusal(checkErrors, "check all objects found");
        if (!compile.Success)
            return $"[Error] The static analysis did not run: check all objects did not succeed ({compile.FailureReason ?? "no reason given"}). " +
                   "No report was written.";

        try { session.RunStaticAnalysis(checkAll, settingsFile, sarifPath); }
        catch (Exception ex) when (ComCall.IsBusy(ex)) { return McpErrors.EnsureError(ComCall.Describe(ex)); }
        catch (Exception ex) { return $"[Error] The static analysis could not run after the compile check: {ex.Message}"; }
        return null;
    }

    private static string CompileErrorsRefusal(IReadOnlyList<BuildError> compileErrors, string where)
    {
        var first = compileErrors[0];
        string at = first.File is null ? "" : $" ({Path.GetFileName(first.File)}{(first.Line is int l ? $" L{l}" : "")})";
        return $"[Error] The static analysis did not run: {where} {compileErrors.Count} compile error(s), " +
               $"first: {first.Description}{at}. Fix them (twincat_plc_check_all_objects, twincat_get_error_list) and run it again. " +
               "No report was written.";
    }

    private static string Location(StaticAnalysisFinding f)
    {
        if (f.File is null && f.Line is null) return "";
        string line = f.Line is int l ? $"L{l}{(f.Column is int c ? $":{c}" : "")}" : "";
        return " " + string.Join(" ", new[] { f.File, line }.Where(s => !string.IsNullOrEmpty(s)));
    }
}
