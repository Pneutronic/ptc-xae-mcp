namespace PtcXaeMcp.WinForms.TwinCat;

// Issue #172: Windows can refuse a SetForegroundWindow (another window just took input, a menu is open), and a
// change it accepts can land late. So the foreground is polled after each request, and it is asked again a few
// times within a short bound; the foreground lock itself is never worked around.
internal static class ForegroundRaise
{
    public const int Attempts = 3;

    /// <summary>How long each request may take to show before the next one.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PollStep = TimeSpan.FromMilliseconds(100);

    /// <summary>True as soon as <paramref name="isForeground"/> holds; false after <see cref="Attempts"/> requests.</summary>
    public static bool Run(Action raise, Func<bool> isForeground, Action<TimeSpan> sleep)
    {
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            raise();
            for (var waited = TimeSpan.Zero; ; waited += PollStep)
            {
                if (isForeground()) return true;
                if (waited >= Settle) break;
                sleep(PollStep);
            }
        }
        return false;
    }
}
