namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Answers the one question the TwinSAFE editor asks while it saves a group that does not validate yet
/// ("There were validation errors, continue save?") with Yes, on a Win32-only thread, because the save call
/// blocks until the box is answered. A group in work never validates: its variables are not linked to alias
/// devices or not used yet. Saving it is what the editor offers a person too; nothing is verified or downloaded.
/// Any other dialog is left alone.
/// </summary>
internal sealed class SafetySaveQuestion : IDisposable
{
    private readonly XaeWindowScope _scope;
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile bool _answered;

    public SafetySaveQuestion(XaeWindowScope scope)
    {
        _scope = scope;
        _thread = new Thread(Loop) { IsBackground = true, Name = "SafetySaveQuestion" };
        _thread.Start();
    }

    /// <summary>True once the question was seen and answered with Yes.</summary>
    public bool Answered => _answered;

    public void Dispose()
    {
        _stop = true;
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>The editor's question, by its text (the editor shows it in English in every XAE language).</summary>
    internal static bool IsValidationQuestion(XaeDialog d) =>
        d.IsMessageBox && d.Texts.Any(t =>
            t.Contains("validation errors", StringComparison.OrdinalIgnoreCase) &&
            t.Contains("continue save", StringComparison.OrdinalIgnoreCase));

    private void Loop()
    {
        var pressed = new HashSet<IntPtr>();
        while (!_stop)
        {
            try
            {
                foreach (XaeDialog d in XaeDialogs.Find(_scope, IsValidationQuestion))
                {
                    if (!pressed.Add(d.Hwnd)) continue;
                    XaeDialogs.Execute(d, XaeDialogs.PlanClick(d, XaeDialogs.IDYES, "Yes", "Ja", "Oui", "Sì"));
                    _answered = true;
                }
            }
            catch (Exception) { /* a Win32 hiccup never ends the watcher */ } // com-allow: Win32-only watcher thread
            Thread.Sleep(150);
        }
    }
}
