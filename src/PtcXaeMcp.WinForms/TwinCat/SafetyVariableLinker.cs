using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Links one variable of the open TwinSAFE group editor to an alias-device IO the way a person does: the
/// "Variables" table of the editor, the <c>...</c> button of the variable's source or target cell, and the editor's
/// own mapping dialog (a tree Project &gt; Group &gt; alias folders &gt; alias device &gt; channel &gt; IO). The editor
/// creates the usage; nothing is written from here. Driven by UI Automation and posted key messages only: no
/// foreground, no mouse. Every step that can be checked is checked before OK is pressed; on any doubt the dialog is
/// cancelled and an <see cref="InvalidOperationException"/> says what was seen.
/// </summary>
internal static class SafetyVariableLinker
{
    private const string GridId = "mDgVariables";
    private const string TabControlId = "mTabControl";
    private const string TreeId = "mTreeView";
    private const string OkButtonId = "mOkButton";
    private const int NameColumn = 0;
    private const int SourceColumn = 2;
    private const int TargetColumn = 3;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const int VK_SHIFT = 0x10;
    private const int VK_SPACE = 0x20;
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(120);

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);

    /// <summary>
    /// Links <paramref name="link"/> in the editor that <paramref name="xaeMainWindow"/> shows and returns the usage
    /// text the editor's table shows afterwards (e.g. "Device.Input (Group)").
    /// </summary>
    public static string Link(IntPtr xaeMainWindow, SafetyVariableLink link)
    {
        AutomationElement main = AutomationElement.FromHandle(xaeMainWindow)
            ?? throw new InvalidOperationException("the XAE main window is not reachable by UI Automation");
        if (FindDialog(main) is not null)
            throw new InvalidOperationException("a mapping dialog of the TwinSAFE editor is already open in the XAE; close it first");

        int column = link.FromDevice ? SourceColumn : TargetColumn;
        GridPattern grid = FindGrid(main);
        int row = FindRow(grid, link.Variable);
        AutomationElement cell = grid.GetItem(row, column);
        IReadOnlyList<string> before = UsageTexts(cell);
        if (before.Count > 0)
            throw new InvalidOperationException(
                $"the editor already shows '{string.Join("', '", before)}' as {link.Side} of '{link.Variable}'; the dialog would replace it");

        OpenDialog(xaeMainWindow, grid, row, column);
        AutomationElement dialog = WaitForDialog(main)
            ?? throw new InvalidOperationException(
                $"the editor's mapping dialog did not open within {DialogTimeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s");

        try
        {
            AutomationElement leaf = FindIo(dialog, link);
            Select(dialog, leaf, link);
        }
        catch
        {
            Cancel(dialog);
            throw;
        }

        Invoke(dialog.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, OkButtonId))
            ?? throw new InvalidOperationException("the mapping dialog has no OK button"));
        WaitUntilClosed(main);

        // The table is rebuilt after the change: resolve the row again.
        grid = FindGrid(main);
        IReadOnlyList<string> after = UsageTexts(grid.GetItem(FindRow(grid, link.Variable), column));
        string expected = link.Device + ".";
        string? shown = after.FirstOrDefault(t => t.StartsWith(expected, StringComparison.Ordinal)
            && (link.Io is null || t.StartsWith(expected + link.Io + " (", StringComparison.Ordinal) || string.Equals(t, expected + link.Io, StringComparison.Ordinal)));
        return shown ?? throw new InvalidOperationException(
            $"after OK the editor shows {(after.Count == 0 ? "nothing" : "'" + string.Join("', '", after) + "'")} as {link.Side} of '{link.Variable}', " +
            $"not '{link.Device}{(link.Io is null ? "" : "." + link.Io)}'");
    }

    // ---- the Variables table ---------------------------------------------------------------------------

    private static GridPattern FindGrid(AutomationElement main)
    {
        var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, GridId);
        AutomationElement? grid = main.FindFirst(TreeScope.Descendants, byId);
        if (grid is null)
        {
            // Another tab of the editor's lower pane is in front: bring "Variables" (the first tab) forward.
            AutomationElement? tabs = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, TabControlId));
            AutomationElement? first = tabs?.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem));
            if (first is not null && first.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object? select))
            {
                ((SelectionItemPattern)select).Select();
                Thread.Sleep(500);
                grid = main.FindFirst(TreeScope.Descendants, byId);
            }
        }
        if (grid is null)
            throw new InvalidOperationException("the editor's Variables table was not found (is the group open in the graphical TwinSAFE editor?)");
        return grid.GetCurrentPattern(GridPattern.Pattern) as GridPattern
            ?? throw new InvalidOperationException("the editor's Variables table cannot be read by row and column");
    }

    // Rows are virtualized; GetItem realizes the one asked for.
    private static int FindRow(GridPattern grid, string variable)
    {
        int rows = grid.Current.RowCount;
        for (int i = 0; i < rows; i++)
        {
            AutomationElement? name = grid.GetItem(i, NameColumn);
            if (name is not null && string.Equals(name.Current.Name, variable, StringComparison.Ordinal)) return i;
        }
        throw new InvalidOperationException(
            $"the editor's Variables table has no variable '{variable}' ({rows.ToString(CultureInfo.InvariantCulture)} rows)");
    }

    // The usage texts of a source/target cell: every text except the caption of the "..." button.
    private static List<string> UsageTexts(AutomationElement cell)
    {
        var texts = new List<string>();
        foreach (AutomationElement t in cell.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)))
        {
            string name = t.Current.Name ?? string.Empty;
            if (name.Length > 0 && name != "...") texts.Add(name);
        }
        return texts;
    }

    private static void OpenDialog(IntPtr xaeMainWindow, GridPattern grid, int row, int column)
    {
        AutomationElement nameCell = grid.GetItem(row, NameColumn);
        if (nameCell.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object? scroll)) ((ScrollItemPattern)scroll).ScrollIntoView();
        Thread.Sleep(300);

        AutomationElement button = Button(grid, row, column);
        // A row that was just realized keeps its button disabled until the editor re-evaluates its commands, which it
        // does on a key release. Shift alone changes nothing in the XAE.
        var clock = Stopwatch.StartNew();
        while (!button.Current.IsEnabled && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            PostMessage(xaeMainWindow, WM_KEYDOWN, (IntPtr)VK_SHIFT, (IntPtr)0x002A0001);
            PostMessage(xaeMainWindow, WM_KEYUP, (IntPtr)VK_SHIFT, unchecked((IntPtr)(long)0xC02A0001));
            Thread.Sleep(500);
            button = Button(grid, row, column);
        }
        if (!button.Current.IsEnabled)
            throw new InvalidOperationException(
                "the '...' button of the variable stays disabled (the editor allows no assignment here: online view, a library block, or the group is not opened from its safety project)");
        Invoke(button);
    }

    private static AutomationElement Button(GridPattern grid, int row, int column) =>
        grid.GetItem(row, column).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
        ?? throw new InvalidOperationException("the variable's cell has no '...' button");

    // ---- the mapping dialog ------------------------------------------------------------------------------

    // The dialog is a window child of the XAE main window; it is the one that holds the mapping tree.
    private static AutomationElement? FindDialog(AutomationElement main)
    {
        foreach (AutomationElement window in main.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)))
        {
            if (window.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, TreeId)) is not null)
                return window;
        }
        return null;
    }

    private static AutomationElement? WaitForDialog(AutomationElement main)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < DialogTimeout)
        {
            Thread.Sleep(500);
            if (FindDialog(main) is { } dialog) return dialog;
        }
        return null;
    }

    private static void WaitUntilClosed(AutomationElement main)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            Thread.Sleep(300);
            if (FindDialog(main) is null) { Thread.Sleep(500); return; }
        }
        throw new InvalidOperationException("the mapping dialog did not close after OK; answer it in the XAE");
    }

    // The tree item of the IO: below the one alias device with that name, the one IO with that name (or the only IO).
    // An item's caption is its first text child; the item's own name is a type name.
    private static AutomationElement FindIo(AutomationElement dialog, SafetyVariableLink link)
    {
        AutomationElement tree = dialog.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, TreeId))!;
        var isItem = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem);

        var devices = Captioned(tree, link.Device);
        if (devices.Count == 0)
            throw new InvalidOperationException(
                $"the mapping dialog offers no alias device '{link.Device}' for the {link.Side} of '{link.Variable}' " +
                $"(it lists only IOs of the fitting direction and type: an {(link.FromDevice ? "input" : "output")} is needed here)");
        if (devices.Count > 1)
            throw new InvalidOperationException(
                $"the mapping dialog shows {devices.Count.ToString(CultureInfo.InvariantCulture)} entries named '{link.Device}'; link this one in the editor");

        var leaves = new List<(AutomationElement Item, string Caption)>();
        foreach (AutomationElement item in devices[0].FindAll(TreeScope.Descendants, isItem))
        {
            if (item.FindFirst(TreeScope.Children, isItem) is null) leaves.Add((item, Caption(item)));
        }
        var hits = link.Io is null ? leaves : leaves.Where(l => string.Equals(l.Caption, link.Io, StringComparison.Ordinal)).ToList();
        if (hits.Count == 1) return hits[0].Item;

        string offered = leaves.Count == 0 ? "none" : string.Join(", ", leaves.Select(l => l.Caption).Take(24));
        throw new InvalidOperationException(hits.Count == 0
            ? $"alias device '{link.Device}' offers no IO '{link.Io}' for the {link.Side} of '{link.Variable}' (offered: {offered})"
            : link.Io is null
                ? $"alias device '{link.Device}' offers {leaves.Count.ToString(CultureInfo.InvariantCulture)} IOs; name one after '|' (offered: {offered})"
                : $"alias device '{link.Device}' offers {hits.Count.ToString(CultureInfo.InvariantCulture)} IOs named '{link.Io}'; link this one in the editor");
    }

    // Tree items whose caption (first text child) equals the given one.
    private static List<AutomationElement> Captioned(AutomationElement tree, string caption)
    {
        var result = new List<AutomationElement>();
        var texts = tree.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.NameProperty, caption)));
        foreach (AutomationElement text in texts)
        {
            AutomationElement? item = TreeWalker.ControlViewWalker.GetParent(text);
            if (item is not null && item.Current.ControlType == ControlType.TreeItem && Caption(item) == caption)
                result.Add(item);
        }
        return result;
    }

    private static string Caption(AutomationElement treeItem) =>
        treeItem.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))?.Current.Name ?? string.Empty;

    // The dialog keeps its own selection and takes the tree's current item into it on Space (or a real click);
    // marking the item alone does not count. Its counter must then show exactly this one item.
    private static void Select(AutomationElement dialog, AutomationElement leaf, SafetyVariableLink link)
    {
        if (leaf.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object? scroll)) ((ScrollItemPattern)scroll).ScrollIntoView();
        if (leaf.GetCurrentPattern(SelectionItemPattern.Pattern) is not SelectionItemPattern select)
            throw new InvalidOperationException("the IO's tree item cannot be selected");
        select.Select();
        Thread.Sleep(300);

        var dialogWindow = (IntPtr)dialog.Current.NativeWindowHandle;
        if (dialogWindow == IntPtr.Zero)
            throw new InvalidOperationException("the mapping dialog has no window handle");
        PostMessage(dialogWindow, WM_KEYDOWN, (IntPtr)VK_SPACE, (IntPtr)0x00390001);
        PostMessage(dialogWindow, WM_KEYUP, (IntPtr)VK_SPACE, unchecked((IntPtr)(long)0xC0390001));

        var clock = Stopwatch.StartNew();
        int? count = null;
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            Thread.Sleep(250);
            count = SelectedCount(dialog);
            if (count == 1) return;
        }
        throw new InvalidOperationException(
            $"the mapping dialog did not take '{link.Device}{(link.Io is null ? "" : " | " + link.Io)}' as its selection " +
            $"(selected items: {count?.ToString(CultureInfo.InvariantCulture) ?? "not readable"}, expected 1)");
    }

    // The dialog shows "<label>: <n>"; the number is the only numeric text directly in the window.
    private static int? SelectedCount(AutomationElement dialog)
    {
        foreach (AutomationElement t in dialog.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)))
        {
            if (int.TryParse(t.Current.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n;
        }
        return null;
    }

    private static void Cancel(AutomationElement dialog)
    {
        try
        {
            if (dialog.TryGetCurrentPattern(WindowPattern.Pattern, out object? window)) ((WindowPattern)window).Close();
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
        {
            // The caller's own error is the one to report; a dialog that stayed open shows up as a blocking dialog.
        }
    }

    private static void Invoke(AutomationElement element)
    {
        if (element.GetCurrentPattern(InvokePattern.Pattern) is not InvokePattern invoke)
            throw new InvalidOperationException("a button of the TwinSAFE editor cannot be pressed by UI Automation");
        invoke.Invoke();
    }
}
