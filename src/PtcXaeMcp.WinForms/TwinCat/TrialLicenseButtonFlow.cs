namespace PtcXaeMcp.WinForms.TwinCat;

// twincat_open_license_manager_and_request_trial. The 'Aktiviere 7 Tage Testlizenz...' button is a
// Win32 child of the License editor page, and that page exists only while SYSTEM > License is open in
// the shared system-manager editor. Live (TcXaeShell 4026, 2026-10-08, right after open_project):
// LookupTreeItem("TIRC^License") does not open it, and selecting the Solution-Explorer row alone does
// not either while no system-manager editor is open — the row has to be activated (Enter). So: click
// when the button is already there; otherwise open the editor once and retry the click while the page
// renders. Pure, so the sequence is unit-tested without an XAE.
internal static class TrialLicenseButtonFlow
{
    /// <summary>The result: whether the button was clicked, and what opening the editor reported (null when it was not needed).</summary>
    public sealed record Outcome(bool Clicked, string? OpenEditorNote, bool ForegroundRefused = false);

    /// <summary>What opening SYSTEM &gt; License reported.</summary>
    public sealed record EditorOpen(string Note, bool ForegroundRefused = false);

    public static readonly TimeSpan PollStep = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// <paramref name="tryClick"/> first; when it finds no button, <paramref name="openEditor"/> once (it never
    /// throws and returns a note), then <paramref name="tryClick"/> every <see cref="PollStep"/> until
    /// <paramref name="retryWindow"/> has elapsed.
    /// </summary>
    public static Outcome Run(Func<bool> tryClick, Func<EditorOpen> openEditor, TimeSpan retryWindow, Action<TimeSpan> sleep)
    {
        if (tryClick()) return new Outcome(true, null);

        EditorOpen editor = openEditor();
        for (var waited = TimeSpan.Zero; waited < retryWindow; waited += PollStep)
        {
            sleep(PollStep);
            if (tryClick()) return new Outcome(true, editor.Note);
        }
        return new Outcome(false, editor.Note, editor.ForegroundRefused);
    }

    /// <summary>
    /// The COM reads that find SYSTEM &gt; License, repeated while the XAE rejects calls (right after a project
    /// reload it does, without any dialog). Only reads go through here, never the click or a keystroke.
    /// </summary>
    public static T ReadWhenIdle<T>(Func<T> read, TimeSpan timeout) => ComBusyRetry.Run(read, timeout, PollStep);

    /// <summary>
    /// The tool result. A refused foreground is the cause of the missing button, so it comes first (issue #172).
    /// </summary>
    public static string Describe(Outcome outcome)
    {
        string opened = outcome.OpenEditorNote is null ? "" : $" (License editor: {outcome.OpenEditorNote})";
        if (outcome.Clicked)
            return "License Manager opened and 'Aktiviere 7 Tage Testlizenz' button clicked" + opened + ". " +
                   "Call twincat_generate_trial_licenses to handle the confirmation and security-code dialogs.";
        if (outcome.ForegroundRefused)
            return "[Error] Windows refused to bring the XAE to the foreground, so the License editor was not opened. " +
                   "Click the XAE window, then call twincat_open_license_manager_and_request_trial again." + opened;
        return "[Error] License Manager button not found via Win32 child-window search" + opened + ". " +
               "Open SYSTEM > License manually, click 'Aktiviere 7 Tage Testlizenz', " +
               "then call twincat_generate_trial_licenses.";
    }
}
