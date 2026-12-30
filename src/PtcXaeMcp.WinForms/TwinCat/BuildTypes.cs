namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed record BuildError(
    string Level,
    string Description,
    string? File,
    int? Line);

// Evidence that a translation actually ran: the newest compile artifact and how
// old it is. AgeSeconds is what makes a stale "Build succeeded" visible — an
// artifact that is minutes old did not come from the build that just returned.
internal sealed record BuildArtifactInfo(
    string Path,
    DateTime LastWriteUtc,
    double AgeSeconds);

internal sealed record BuildResult(
    bool Success,
    int FailedProjects,
    IReadOnlyList<BuildError> Errors,
    string Log = "",
    // The compiler's own summary line from THIS build ("N errors, M warnings"),
    // or null when the build produced no such line — which is itself the signal
    // that nothing was translated.
    string? CompilerSummary = null,
    BuildArtifactInfo? Artifact = null,
    // Issue #152 C-10: why the build does not count as succeeded (null when it does).
    string? FailureReason = null,
    // How the result was produced, when that matters to the caller (e.g. which way "Check all objects" ran).
    string? Note = null);

internal sealed record ActivateResult(
    bool Success,
    string Message,
    // Which radio the "Applikation … seit dem letzten Download geändert" login
    // modal was confirmed with ("none" when no modal appeared / autoConfirmLogin
    // was off, "online_change", "download", or "login_without_change").
    string LoginModalHandled = "none",
    // Post-activation PLC online state (null when not probed, i.e. autoConfirmLogin off).
    bool? PlcOnline = null,
    string? RunState = null,
    // True only when TwinCAT was restarted into the new configuration and the target's system read Run again; false
    // for a registry-only activation and for every failure. Callers decide on this, never on the message text.
    bool Restarted = false);

/// <summary>What an activation answered: the tool text, and whether TwinCAT was restarted into the configuration.</summary>
internal sealed record ActivationOutcome(string Text, bool Restarted);

internal sealed record ErrorListClearResult(
    bool Success,
    int ClearedCount,
    string Message,
    int RemainingCount = -1);

// ---- save-project verification ----
// One document that was dirty before the save, with the evidence that decides
// whether it really reached the disk: the file's timestamp before and after.
internal sealed record SavedDocument(
    string Path,
    bool SavedFlagAfter,
    DateTime? MtimeBefore,
    DateTime? MtimeAfter,
    bool ContentMatchesXae = false)
{
    public bool FileChanged => MtimeAfter is not null && MtimeAfter != MtimeBefore;
    public bool Flushed => SavedFlagAfter && FileChanged;

    /// <summary>
    /// Not rewritten because the file already holds what the XAE holds — e.g. a rename wrote the POU and its callers
    /// itself (#94). Needs the XAE's saved flag AND a content comparison of the file with the XAE object
    /// (<see cref="ContentMatchesXae"/>); an unchanged timestamp alone proves nothing.
    /// </summary>
    public bool AlreadyOnDisk => SavedFlagAfter && !FileChanged && MtimeAfter is not null && ContentMatchesXae;

    /// <summary>The flag is set but the file was not rewritten: a candidate for the content comparison.</summary>
    public bool NeedsContentCheck => SavedFlagAfter && !FileChanged && MtimeAfter is not null && !ContentMatchesXae;

    /// <summary>
    /// The source file of an XAE document. The editor of a member (an action, method, …) reports
    /// <c>…\P.TcPOU;P.A_Name</c>: the file, then <c>;</c> and the member (#94, TwinCAT 3.1.4024). Any other path is
    /// returned as given.
    /// </summary>
    public static string FileOf(string documentPath)
    {
        int nameStart = documentPath.LastIndexOfAny(['\\', '/']) + 1;
        int semi = documentPath.IndexOf(';', nameStart);
        if (semi <= nameStart) return documentPath;
        string file = documentPath[..semi];
        return System.IO.Path.GetExtension(file).StartsWith(".Tc", StringComparison.OrdinalIgnoreCase) ? file : documentPath;
    }
}

internal sealed record SaveProjectResult(
    bool Success,
    string? SolutionPath,
    IReadOnlyList<SavedDocument> Documents,
    string Message,
    IReadOnlyList<string>? Failures = null);

/// <summary>The text of a save_project result from the per-document evidence. Pure — unit-tested.</summary>
internal static class SaveProjectReport
{
    /// <summary>Documents that neither reached the disk nor already held the XAE's state.</summary>
    public static List<SavedDocument> NotSaved(IReadOnlyList<SavedDocument> results) =>
        results.Where(r => !r.Flushed && !r.AlreadyOnDisk).ToList();

    public static string Message(string? slnPath, IReadOnlyList<SavedDocument> results, IReadOnlyList<string> failures)
    {
        if (results.Count == 0 && failures.Count > 0)
            return $"[Error] The save failed: {string.Join("; ", failures)}. Unsaved changes are still open in the XAE.";
        if (results.Count == 0)
            return slnPath is null
                ? "Saved. No dirty editor documents were open."
                : $"Saved: {slnPath}. No dirty editor documents were open.";

        var notSaved = NotSaved(results);
        if (notSaved.Count == 0 && failures.Count == 0)
        {
            var already = results.Where(r => r.AlreadyOnDisk).ToList();
            int flushed = results.Count - already.Count;
            return $"Saved and verified on disk: {flushed} document(s) flushed" +
                   (already.Count == 0 ? "" :
                       $", {already.Count} already on disk ({string.Join(", ", already.Select(r => Path.GetFileName(r.Path)))}: " +
                       "not rewritten, the file already holds what the XAE holds, compared by content)") +
                   (slnPath is null ? "." : $" ({slnPath}).");
        }

        var detail = notSaved.Select(r =>
            $"{Path.GetFileName(r.Path)} [savedFlag={r.SavedFlagAfter}, fileChanged={r.FileChanged}]");
        return "[Error] Save did NOT reach the disk for: " + string.Join(", ", detail) +
               (failures.Count > 0 ? " | save errors: " + string.Join("; ", failures) : "") +
               ". The file on disk is still the old version — do not build or commit from it.";
    }
}

// ---- build-recovery ----

internal sealed record LogoutPlcResult(bool WasOnline, bool? IsOnlineNow, string Message);

internal sealed record CleanResult(bool Success, string Message);

internal sealed record RebuildResult(
    bool Success,
    int FailedProjects,
    IReadOnlyList<BuildError> Errors,
    string Log = "",
    string? CompilerSummary = null,
    BuildArtifactInfo? Artifact = null,
    // Issue #152 C-10: why the build does not count as succeeded (null when it does).
    string? FailureReason = null);

// ---- plc-login ----

internal enum LoginMode { OnlineChange, Download, LoginWithoutChange }

internal sealed record LoginPlcResult(
    bool Success,
    string Mode,
    string DialogHandled,
    bool? IsOnlineNow,
    string? RunState,
    string Message);

// ---- runtime-activation ----

internal enum LicenseStatus { Present, Trial, Expired, Missing, Unknown }

internal sealed record LicenseEntry(
    string Id,
    string Name,
    LicenseStatus Status,
    DateTime? ExpiryDate,
    string? OrderNo = null,
    int? Count = null,
    int? Used = null,
    int? ResultCode = null);

internal sealed record LicenseInfoResult(
    IReadOnlyList<LicenseEntry> Licenses,
    string RawXml);

internal sealed record RequiredLicense(
    string LicenseId,
    string? OrderNo,
    string? Description);

internal sealed record RequiredLicensesResult(
    IReadOnlyList<RequiredLicense> Licenses,
    string RawXml);

internal sealed record AddRequiredLicenseResult(
    bool Added,
    bool WasAlreadyPresent,
    IReadOnlyList<RequiredLicense> RequiredLicenses,
    string Message);

internal sealed record RemoveRequiredLicenseResult(
    bool Removed,
    bool WasAbsent,
    IReadOnlyList<RequiredLicense> RequiredLicenses,
    string Message);
