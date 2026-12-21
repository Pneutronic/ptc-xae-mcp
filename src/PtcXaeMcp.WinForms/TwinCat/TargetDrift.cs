namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>The target NetId twincat_set_target set and confirmed in this server session, for one solution.</summary>
internal sealed record SessionTarget(string SolutionPath, string NetId);

/// <summary>
/// Issue #155: the XAE can put the solution's target back on the local system on its own (seen after its prompt
/// "Update NetIds of I/O devices"), and twincat_activate_config takes the target the XAE holds at call time. So an
/// activation compares that target with the one twincat_set_target set in this session and refuses on a mismatch,
/// instead of activating on another system. Only literal AMS NetIds are compared; anything else is not judged.
/// </summary>
internal static class TargetDrift
{
    /// <summary>The refusal / warning sentence when the target differs from the one set, else null.</summary>
    public static string? Check(SessionTarget? set, string? solutionPath, string? currentNetId)
    {
        if (set is null || solutionPath is null || currentNetId is null) return null;
        if (!string.Equals(Path.GetFullPath(set.SolutionPath), Path.GetFullPath(solutionPath), StringComparison.OrdinalIgnoreCase))
            return null;
        if (!AmsNetIdText.IsLiteral(set.NetId) || !AmsNetIdText.IsLiteral(currentNetId)) return null;
        if (string.Equals(set.NetId.Trim(), currentNetId.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        return $"The project's target is now {currentNetId.Trim()}, but twincat_set_target set {set.NetId.Trim()} in this " +
               "session: the target was changed since (the XAE resets it on its own, e.g. after its prompt " +
               "'Update NetIds of I/O devices').";
    }
}
