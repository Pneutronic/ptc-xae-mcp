namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Issue #147: on a User-Mode Runtime StartRestartTwinCAT() right after ActivateConfiguration() failed with
/// E_UNEXPECTED (0x8000FFFF), while the same call alone (twincat_restart_runtime) restarted the runtime. When the call
/// fails with E_UNEXPECTED and the target still reads Run after a pause (no restart began), it is called once more.
/// A target that left Run is already restarting: the activation wait judges it, a second call would restart it again.
/// </summary>
internal static class RestartRetry
{
    internal const int EUnexpected = unchecked((int)0x8000FFFF);

    internal static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(3);

    /// <summary>Calls <paramref name="restart"/>; returns a note for the result when the first call failed, else null.</summary>
    public static string? Run(Action restart, Func<TargetStateReading> readState, Action<TimeSpan> sleep, TimeSpan pause)
    {
        ArgumentNullException.ThrowIfNull(restart);
        ArgumentNullException.ThrowIfNull(readState);
        ArgumentNullException.ThrowIfNull(sleep);
        try
        {
            restart();
            return null;
        }
        catch (Exception first) when (IsUnexpected(first))
        {
            sleep(pause);
            TargetStateReading now = readState();
            if (!now.IsRun)
                return $"StartRestartTwinCAT() reported {first.Message}, but the target left Run ({now}), so the restart " +
                       "was not called again.";
            restart();   // a second failure is the activation's failure
            return $"StartRestartTwinCAT() first reported {first.Message}; the target still read Run, so it was called once more.";
        }
    }

    internal static bool IsUnexpected(Exception ex) =>
        ex.HResult == EUnexpected
        || (ex.InnerException is { } inner && inner.HResult == EUnexpected)
        || ex.Message.Contains("0x8000FFFF", StringComparison.OrdinalIgnoreCase);
}
