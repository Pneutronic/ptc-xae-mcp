using System.Diagnostics;
using System.Globalization;

namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    private const string VsViewKindPrimary = "{00000000-0000-0000-0000-000000000000}";
    private const int VsSaveChangesNo = 2;
    private static readonly TimeSpan SafetyEditorOpenTimeout = TimeSpan.FromSeconds(60);

    // The script is run by the TwinSAFE group editor itself, through its command line: the editor creates the model
    // elements, lays them out and writes the group file, exactly as if a person had typed the text. Nothing is written
    // to the safety files from here. The order is: check on disk (no editor), open the group in the editor, send the
    // whole script (one editor transaction, all or nothing), save, read the file back.
    //
    // When the editor rejects the script it gives no reason. The statements are then sent one by one to find the first
    // one it refuses; the ones before it were applied by that, so the editor document is closed without saving to
    // drop them again. That is safe because the run starts only on a document without unsaved changes.
    public string SafetyRunCommands(string? group, string commands, bool save)
    {
        string splcprojPath = SafetyProjectPath()
            ?? throw new InvalidOperationException(NoSafetyProject);
        SafetyCommandPlan plan = SafetyCommandPlanner.Plan(splcprojPath, group, commands);

        object item = ComBusyRetry.Run(() => FindSafetyProjectItem(GetActiveTcDte(), plan.SalFullPath, splcprojPath), OpenTimeout)
            ?? throw new InvalidOperationException(
                $"'{plan.SalRelativePath}' is registered in the .splcproj but the XAE has no project item for it. " +
                "Nothing was changed. Close and reopen the solution so the XAE loads the safety project as it is on disk.");

        if (ComBusyRetry.Run(() => SafetyDocumentIsDirty(item), OpenTimeout))
            throw new InvalidOperationException(
                $"The editor of group '{plan.Group}' has unsaved changes, so the checks against the saved file would not hold. " +
                "Nothing was changed. Save them (twincat_save_project) or discard them in the XAE, then run the script again.");

        (IntPtr main, IntPtr box) = OpenSafetyGroupEditor(item, plan.Group);

        TimeSpan timeout = TimeSpan.FromSeconds(Math.Min(600, 30 + plan.Commands.Count));
        SafetyCommandOutcome outcome = SafetyCommandLineBox.Send(box, SafetyCommandScript.Join(plan.Commands), timeout);
        if (outcome == SafetyCommandOutcome.NoAnswer)
            throw new InvalidOperationException(
                $"The TwinSAFE editor did not answer within {timeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s. " +
                "Whether the script was applied is not known: look for an XAE dialog (twincat_xae_dialogs), then read the group in the editor before running it again.");

        if (outcome == SafetyCommandOutcome.Rejected)
        {
            SafetyCommand? refused = FindRefusedStatement(box, plan);
            if (refused is not null)
            {
                string dropped = DiscardSafetyDocument(item);
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"The TwinSAFE editor refused statement #{refused.Number} '{refused.Text}' ") +
                    "(it gives no reason; usual causes: a port name the block does not have, a deactivated port, a name the editor does not allow). " +
                    $"No statement of the script is kept: {dropped}");
            }
            // The editor refused the script as a whole but took every statement on its own: they are applied now.
        }

        if (!save)
            return SafetyCommandPlanner.Describe(plan, saved: false);

        bool notValid;
        try
        {
            notValid = AfterMutation(() => SaveSafetyDocument(item, main));
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException(
                $"The editor accepted the script, but saving group '{plan.Group}' failed ({DescribeComError(ex)}). " +
                "The changes are in the open editor only: save with twincat_save_project and read the group back with twincat_safety_read_program.", ex);
        }

        SafetyCommandPlanner.ReadBack(plan);
        return SafetyCommandPlanner.Describe(plan, saved: true) + (notValid ? SavedNotValidNote : "");
    }

    // Links are made by the TwinSAFE editor too: its Variables table and its mapping dialog are driven like a person
    // drives them (SafetyVariableLinker). Checked on disk first; one link after the other; when one fails the editor
    // document is closed without saving, so the links made before it are dropped again and the file stays as it was.
    public string SafetyLinkVariables(string? group, string links, bool save)
    {
        string splcprojPath = SafetyProjectPath()
            ?? throw new InvalidOperationException(NoSafetyProject);
        SafetyVariableLinkPlan plan = SafetyVariableLinkPlanner.Plan(splcprojPath, group, links);

        object item = ComBusyRetry.Run(() => FindSafetyProjectItem(GetActiveTcDte(), plan.SalFullPath, splcprojPath), OpenTimeout)
            ?? throw new InvalidOperationException(
                $"'{plan.SalRelativePath}' is registered in the .splcproj but the XAE has no project item for it. " +
                "Nothing was changed. Close and reopen the solution so the XAE loads the safety project as it is on disk.");

        if (ComBusyRetry.Run(() => SafetyDocumentIsDirty(item), OpenTimeout))
            throw new InvalidOperationException(
                $"The editor of group '{plan.Group}' has unsaved changes, so the checks against the saved file would not hold. " +
                "Nothing was changed. Save them (twincat_save_project) or discard them in the XAE, then try again.");

        IntPtr main = OpenSafetyGroupEditor(item, plan.Group).Main;

        var shown = new List<string>();
        foreach (SafetyVariableLink link in plan.Links)
        {
            try
            {
                string usage = SafetyVariableLinker.Link(main, link);
                shown.Add($"{link.Variable} {(link.FromDevice ? "<-" : "->")} {usage}");
            }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                string dropped = shown.Count == 0 && !ComBusyRetry.Run(() => SafetyDocumentIsDirty(item), OpenTimeout)
                    ? "nothing was changed."
                    : DiscardSafetyDocument(item);
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"Link #{link.Number} '{link.Text}' failed: {ex.Message}. ") +
                    $"No link of this call is kept: {dropped}", ex);
            }
        }

        if (!save)
            return SafetyVariableLinkPlanner.Describe(plan, readBack: null, shown);

        bool notValid;
        try
        {
            notValid = AfterMutation(() => SaveSafetyDocument(item, main));
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException(
                $"The editor took the links, but saving group '{plan.Group}' failed ({DescribeComError(ex)}). " +
                "The changes are in the open editor only: save with twincat_save_project and read them back with twincat_safety_read_io_map.", ex);
        }

        return SafetyVariableLinkPlanner.Describe(plan, SafetyVariableLinkPlanner.ReadBack(plan), shown) + (notValid ? SavedNotValidNote : "");
    }

    // Opens the group in its editor (a tab behind the user's work, like twincat_open_object) and waits for the
    // editor's command line. Exactly one group editor may be open: the boxes of several cannot be told apart.
    private static (IntPtr Main, IntPtr CommandLine) OpenSafetyGroupEditor(object item, string group)
    {
        IntPtr main;
        try
        {
            main = ComBusyRetry.Run(() =>
            {
                dynamic window = ((dynamic)item).Open(VsViewKindPrimary);
                window.Visible = true;
                return (IntPtr)TryGetXaeMainWindow(GetActiveTcDte());
            }, OpenTimeout);
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException(
                $"The XAE could not open group '{group}' in the TwinSAFE editor: {DescribeComError(ex)}. Nothing was changed.", ex);
        }

        var clock = Stopwatch.StartNew();
        IReadOnlyList<IntPtr> boxes = [];
        while (clock.Elapsed < SafetyEditorOpenTimeout)
        {
            boxes = SafetyCommandLineBox.Find(main);
            if (boxes.Count > 0) break;
            Thread.Sleep(500);
        }

        return boxes.Count switch
        {
            1 => (main, boxes[0]),
            0 => throw new InvalidOperationException(
                $"The editor of group '{group}' shows no command line after {SafetyEditorOpenTimeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s " +
                "(only the graphical TwinSAFE editor has one). Nothing was changed."),
            _ => throw new InvalidOperationException(
                $"{boxes.Count.ToString(CultureInfo.InvariantCulture)} TwinSAFE group or user-FB editors are open and their command lines cannot be told apart. " +
                $"Nothing was changed. Close the others in the XAE so that only group '{group}' is open, then try again."),
        };
    }

    // The first statement the editor does not take on its own; null when it takes them all.
    private static SafetyCommand? FindRefusedStatement(IntPtr box, SafetyCommandPlan plan)
    {
        foreach (SafetyCommand command in plan.Commands)
        {
            if (SafetyCommandLineBox.Send(box, command.Text + ";", TimeSpan.FromSeconds(60)) != SafetyCommandOutcome.Accepted)
                return command;
        }
        return null;
    }

    private static bool SafetyDocumentIsDirty(object item)
    {
        object? document = SafetyDocumentOrNull(item);
        return document is not null && !(bool)((dynamic)document).Saved;
    }

    // ProjectItem.Document throws or is null while the item has no open editor.
    private static object? SafetyDocumentOrNull(object item)
    {
        try { return (object?)((dynamic)item).Document; }
        catch (Exception ex) when (ComCall.NotBusy(ex)) { return null; }
    }

    private const string SavedNotValidNote =
        "\n[Warn] The group does not validate yet: the editor asked 'There were validation errors, continue save?' and was answered Yes, " +
        "so the group is saved as it is. Usual while it is in work (variables not linked to an alias device or not used yet); " +
        "the entries are in twincat_get_error_list and must be gone before the safety project can be verified.";

    // Saves the group in its editor. True when the editor asked whether to save although the group does not
    // validate and got Yes (SafetySaveQuestion); the Save call blocks on that question until it is answered.
    private static bool SaveSafetyDocument(object item, IntPtr main)
    {
        object document = SafetyDocumentOrNull(item)
            ?? throw new InvalidOperationException("the group's editor is no longer open");
        if ((bool)((dynamic)document).Saved) return false;

        bool answered;
        using (var question = new SafetySaveQuestion(XaeWindowScope.For(main)))
        {
            ((dynamic)document).Save();
            answered = question.Answered;
        }
        if (!(bool)((dynamic)document).Saved)
            throw new InvalidOperationException("the editor still reports unsaved changes after Save (a validation question may have been answered with No)");
        return answered;
    }

    // Closes the group's editor without saving. Returns what happened, for the error text.
    private static string DiscardSafetyDocument(object item)
    {
        try
        {
            AfterMutation<object?>(() =>
            {
                if (SafetyDocumentOrNull(item) is { } document) ((dynamic)document).Close(VsSaveChangesNo);
                return null;
            });
            return "the group's editor was closed without saving, the group file is unchanged.";
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            return $"closing the group's editor without saving FAILED ({DescribeComError(ex)}) — the statements before the refused one are " +
                   "still in the open editor: close it in the XAE WITHOUT saving.";
        }
    }
}
