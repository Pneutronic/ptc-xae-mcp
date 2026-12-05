namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>How far a tool may go with an XAE dialog.</summary>
internal enum XaeDialogClass
{
    /// <summary>Known and harmless to answer (a file changed outside the editor, Go To).</summary>
    KnownSafe,
    /// <summary>Confirms a target-system, delete, safety or license action: only a person answers it, in the XAE.</summary>
    KnownDestructive,
    /// <summary>Neither; may be answered, but not with a destructive button.</summary>
    Unknown,
}

/// <summary>
/// Sorts XAE dialogs by their title and texts, German and English. The destructive patterns are fixed here and
/// cannot be relaxed by any setting: a dialog that activates, restarts, downloads, logs in, deletes, touches safety
/// or asks for a license security code is never answered by a tool. Pure — unit-tested.
/// </summary>
internal static class XaeDialogClassifier
{
    // Matched case-insensitively against the title and every text of the dialog.
    private static readonly string[] DestructiveText =
    [
        "aktivier", "activate", "activation",
        "neustart", "neu starten", "restart",
        "run-modus", "run mode", "betriebsmodus", "config mode", "konfigurationsmodus",
        "download", "online change", "online-change", "onlinechange", "einloggen", "log in", "login",
        "boot project", "bootprojekt", "boot-projekt",
        "löschen", "delete", "entfernen", "remove",
        "safety", "twinsafe", "sicherheitscode", "security code",
        "lizenz", "license", "licence",
        "überschreiben", "overwrite", "ersetzen", "replace",
    ];

    // A button whose caption contains one of these is never pressed by a tool, whatever the dialog.
    private static readonly string[] DestructiveButton =
    [
        "aktivier", "activate", "neu starten", "restart", "download", "einloggen", "login", "log in",
        "löschen", "delete", "entfernen", "remove", "überschreiben", "overwrite", "ersetzen", "replace",
        "online change", "online-change",
    ];

    private static readonly (string Title, string Text)[] SafeShapes =
    [
        ("", "außerhalb"), ("", "ausserhalb"), ("", "outside the editor"), ("", "outside of the editor"),
        ("", "has been modified outside"), ("gehe zu", ""), ("go to", ""),
    ];

    // Information notices that only report a state and offer nothing but OK. Their text can name a destructive word
    // ("…must be resolved before activation") without the dialog doing anything: pressing OK only closes it (issue #84).
    // Exact phrases only; a dialog with any other button stays classified by DestructiveText.
    private static readonly string[] OkOnlyNotices =
    [
        "at least one project file missing",
    ];

    // The same for notices recognised by fragments that all have to occur, one of each group (German or English
    // wording). "<x>.splcproj was created or edited with a newer version … not loaded" names TwinSAFE but only reports
    // that the Safety project stays unloaded (#97). "Fehler beim Erstellen oder Laden des Safety Projekts '<x>'. …
    // not supported" reports that a Safety project could not be loaded, e.g. an alias device type the installed
    // TwinSAFE or ESI files do not know (#112).
    private static readonly string[][][] OkOnlyNoticeFragments =
    [
        [[".splcproj"], ["newer version", "neueren version", "neuere version", "neuerer version"]],
        [["safety projekt", "safety-projekt", "safety project"],
         ["fehler beim erstellen oder laden", "error creating or loading", "error while creating or loading"]],
    ];

    public static XaeDialogClass Classify(string title, IEnumerable<string> texts, IEnumerable<string>? buttons = null)
    {
        var all = texts.Prepend(title).Select(Normalize).Where(t => t.Length > 0).ToList();
        if (IsOkOnlyNotice(all, buttons)) return XaeDialogClass.Unknown;
        if (all.Any(t => DestructiveText.Any(p => t.Contains(p, StringComparison.Ordinal))))
            return XaeDialogClass.KnownDestructive;

        string normalizedTitle = Normalize(title);
        if (SafeShapes.Any(s =>
                (s.Title.Length == 0 || normalizedTitle.Contains(s.Title, StringComparison.Ordinal))
                && (s.Text.Length == 0 || all.Any(t => t.Contains(s.Text, StringComparison.Ordinal)))))
            return XaeDialogClass.KnownSafe;

        return XaeDialogClass.Unknown;
    }

    private static bool IsOkOnlyNotice(List<string> normalizedTexts, IEnumerable<string>? buttons)
    {
        if (buttons is null) return false;
        var captions = buttons.Select(Normalize).Where(c => c.Length > 0).ToList();
        if (captions.Count != 1 || captions[0] != "ok") return false;
        if (normalizedTexts.Any(t => OkOnlyNotices.Any(n => t.Contains(n, StringComparison.Ordinal)))) return true;
        string joined = string.Join(' ', normalizedTexts);
        return OkOnlyNoticeFragments.Any(groups =>
            groups.All(group => group.Any(f => joined.Contains(f, StringComparison.Ordinal))));
    }

    public static bool IsDestructiveButton(string caption)
    {
        string c = Normalize(caption);
        return DestructiveButton.Any(p => c.Contains(p, StringComparison.Ordinal));
    }

    /// <summary>Lower case, accelerator '&amp;' removed, whitespace collapsed.</summary>
    internal static string Normalize(string text) =>
        string.Join(' ', (text ?? string.Empty).Replace("&", "", StringComparison.Ordinal)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static string Name(XaeDialogClass c) => c switch
    {
        XaeDialogClass.KnownSafe => "known-safe",
        XaeDialogClass.KnownDestructive => "known-destructive",
        _ => "unknown",
    };
}
