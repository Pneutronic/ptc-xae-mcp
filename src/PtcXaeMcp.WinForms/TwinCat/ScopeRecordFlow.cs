namespace PtcXaeMcp.WinForms.TwinCat;

// twincat_start_scope_record / twincat_stop_scope_record (issue #169). StartRecord() and StopRecord() return even
// when the Scope refuses: the XAE only writes its reason into the Error List ("Could not start a Record from an
// .svdx File. Extract Configuration first to start a new Record."). So the result is read from the Error List
// entries the call added and from the record state, which TE130x often does not expose. The call itself is made
// exactly once. Pure, so the sequence is unit-tested without an XAE.
internal static class ScopeRecordFlow
{
    public static readonly TimeSpan PollStep = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the Error List is watched for the Scope's reason after the call returned.</summary>
    public static readonly TimeSpan SettleWindow = TimeSpan.FromSeconds(2);

    private const string ExtractConfigurationHint =
        " The measurement project holds a recorded .svdx instead of a scope configuration: in the XAE right-click " +
        "the YT Scope Project > Extract Configuration, then start the recording again.";

    /// <param name="readErrors">The Error List rows; may throw when the list cannot be read.</param>
    /// <param name="call">StartRecord() / StopRecord(). Called once, never repeated.</param>
    /// <param name="readState">A <see cref="ScopeViewState"/> value; null or a throw when it cannot be read.</param>
    public static string Start(
        Func<IReadOnlyList<BuildError>> readErrors, Action call, Func<string?> readState, Action<TimeSpan> sleep) =>
        Run(true, readErrors, call, readState, sleep);

    /// <summary>Same as <see cref="Start"/> for StopRecord().</summary>
    public static string Stop(
        Func<IReadOnlyList<BuildError>> readErrors, Action call, Func<string?> readState, Action<TimeSpan> sleep) =>
        Run(false, readErrors, call, readState, sleep);

    private static string Run(
        bool start, Func<IReadOnlyList<BuildError>> readErrors, Action call, Func<string?> readState, Action<TimeSpan> sleep)
    {
        string method = start ? "StartRecord()" : "StopRecord()";
        IReadOnlyList<BuildError>? before = TryRead(readErrors);

        try { call(); }
        catch (Exception ex) when (ComCall.IsBusy(ex))
        {
            return $"[Error] The XAE was busy and rejected {method} ({ex.Message}). It was not sent again: check " +
                   "twincat_get_scope_record_state, then call the tool again when the XAE is idle.";
        }
        catch (Exception ex)
        {
            Exception inner = ex;
            while (inner.InnerException is not null) inner = inner.InnerException;
            List<BuildError> reasons = Added(before, TryRead(readErrors));
            return $"[Error] {method} failed: {inner.Message}" + Quote(reasons) + Hint(reasons);
        }

        string? state;
        List<BuildError> added = [];
        bool listRead = false;
        // A long Error List takes seconds to read, so the reads themselves count towards the window, too.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var waited = TimeSpan.Zero; ; waited += PollStep)
        {
            bool last = waited >= SettleWindow || clock.Elapsed >= SettleWindow;
            state = TryRead(readState);
            IReadOnlyList<BuildError>? now = before is null ? null : TryRead(readErrors);
            if (now is not null)
            {
                listRead = true;
                added = Added(before, now);
            }

            bool confirmed = state is not null && (state == ScopeViewState.Record) == start;
            if (confirmed || added.Count > 0 || last) break;
            sleep(PollStep);
        }

        if (state is not null && (state == ScopeViewState.Record) == start)
            return $"Recording {(start ? "started" : "stopped")} (state read back: {state})." +
                   (added.Count > 0 ? " New errors in the XAE Error List:" + Lines(added) : "");

        if (added.Count > 0)
            return $"[Error] The XAE reported new errors after {method}, so the recording " +
                   (!start ? "may not have been stopped" : state is null && !added.Any(IsRefusal) ? "may not have started" : "was not started") + "." + Quote(added) + Hint(added) +
                   (state is null && !added.Any(IsRefusal)
                       ? " The record state cannot be read; if these errors are not about the Scope, check the Scope view."
                       : "");

        if (state is not null)
            return $"[Error] {method} returned, but the record state reads '{state}': the recording " +
                   (start ? "did not start." : "is still running.");

        return $"{method} was sent" +
               (listRead ? " and no new error appeared in the XAE Error List" : "; the XAE Error List could not be read") +
               ", but the record state cannot be read, so it is not confirmed that the recording " +
               (start ? "started." : "stopped.") + " Check the Scope view in the XAE.";
    }

    private static T? TryRead<T>(Func<T?> read) where T : class
    {
        // Before the call a failed read only means less can be said; after it, a failure (a busy XAE too) must
        // neither repeat the call nor replace its result.
        try { return read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    // Errors (and the Scope's refusal at any severity) that the list holds now and did not hold before.
    private static List<BuildError> Added(IReadOnlyList<BuildError>? before, IReadOnlyList<BuildError>? after)
    {
        if (before is null || after is null) return [];
        var remaining = before.Select(Key).ToList();
        return after
            .Where(e => !remaining.Remove(Key(e)))
            .Where(e => e.Level == "error" || IsRefusal(e))
            .ToList();
    }

    private static (string, string?, int?) Key(BuildError e) => (e.Description, e.File, e.Line);

    private static bool IsRefusal(BuildError e) =>
        e.Description.Contains(".svdx", StringComparison.OrdinalIgnoreCase) ||
        e.Description.Contains("start a Record", StringComparison.OrdinalIgnoreCase) ||
        e.Description.Contains("No enabled acquisition", StringComparison.OrdinalIgnoreCase);

    private static string Lines(List<BuildError> errors) => string.Concat(errors.Select(e => "\n  " + e.Description));

    private static string Quote(List<BuildError> errors) =>
        errors.Count == 0 ? "" : " XAE Error List:" + Lines(errors) + "\n";

    private static string Hint(List<BuildError> errors) =>
        errors.Any(e => e.Description.Contains(".svdx", StringComparison.OrdinalIgnoreCase)) ? ExtractConfigurationHint : "";
}
