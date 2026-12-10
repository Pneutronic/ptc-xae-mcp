using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>What the editor did with a text sent to its command line.</summary>
internal enum SafetyCommandOutcome
{
    /// <summary>The editor ran the text and cleared the box.</summary>
    Accepted,

    /// <summary>The editor left the text in the box: at least one statement did not apply and it rolled all of them back.</summary>
    Rejected,

    /// <summary>The box did not change in time; the XAE is busy or held by a dialog. What was applied is not known.</summary>
    NoAnswer,
}

/// <summary>
/// The command line of the graphical TwinSAFE group editor: a multi-line text box below the diagram, labelled
/// "Command :". Return runs the whole text in one transaction; on success the editor clears the box, on any failure
/// it rolls back and leaves the text, without a message. The box is a plain Win32 edit control in the XAE process, so
/// it is found by window enumeration and driven by window messages: no foreground, no focus, no mouse.
/// </summary>
internal static class SafetyCommandLineBox
{
    private const uint WM_SETTEXT = 0x000C;
    private const uint WM_GETTEXT = 0x000D;
    private const uint WM_GETTEXTLENGTH = 0x000E;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const int VK_RETURN = 0x0D;
    private const string LabelPrefix = "Command";

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lp);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc fn, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hwnd, EnumProc fn, IntPtr lp);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeoutText(IntPtr hwnd, uint msg, IntPtr wp, StringBuilder lp, uint flags, uint timeoutMs, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeoutString(IntPtr hwnd, uint msg, IntPtr wp, string lp, uint flags, uint timeoutMs, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeoutInt(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp, uint flags, uint timeoutMs, out IntPtr result);

    /// <summary>
    /// The command-line boxes of all open group editors in the XAE that owns <paramref name="xaeMainWindow"/>: the
    /// edit control next to the "Command :" label. One per open group editor; empty when none is open.
    /// </summary>
    public static IReadOnlyList<IntPtr> Find(IntPtr xaeMainWindow)
    {
        var boxes = new List<IntPtr>();
        if (xaeMainWindow == IntPtr.Zero) return boxes;
        _ = GetWindowThreadProcessId(xaeMainWindow, out uint xaePid);
        if (xaePid == 0) return boxes;

        var children = new List<IntPtr>();
        EnumWindows((top, lp) =>
        {
            uint thread = GetWindowThreadProcessId(top, out uint pid);
            if (thread == 0) return true;
            if (pid == xaePid)
                EnumChildWindows(top, (child, lp2) => { children.Add(child); return true; }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);

        foreach (IntPtr label in children)
        {
            if (!ClassOf(label).Contains(".STATIC.", StringComparison.OrdinalIgnoreCase)) continue;
            if (ReadText(label) is not { } caption || !caption.TrimStart().StartsWith(LabelPrefix, StringComparison.Ordinal)) continue;
            IntPtr panel = GetParent(label);
            foreach (IntPtr sibling in children)
            {
                if (GetParent(sibling) == panel && ClassOf(sibling).Contains(".EDIT.", StringComparison.OrdinalIgnoreCase)
                    && !boxes.Contains(sibling))
                    boxes.Add(sibling);
            }
        }
        return boxes;
    }

    /// <summary>
    /// Puts <paramref name="text"/> into the box, sends Return and waits for the editor's answer. The box is left
    /// empty in every case, so a rejected text never stays behind for the next person who types there.
    /// </summary>
    public static SafetyCommandOutcome Send(IntPtr box, string text, TimeSpan timeout)
    {
        if (!SetText(box, text) || !string.Equals(ReadText(box), text, StringComparison.Ordinal))
            return SafetyCommandOutcome.NoAnswer;

        // Posted, not sent: the editor's handler runs on the XAE's UI thread and may take long for a large script.
        if (!PostMessage(box, WM_KEYDOWN, (IntPtr)VK_RETURN, (IntPtr)0x001C0001))
        {
            SetText(box, string.Empty);
            return SafetyCommandOutcome.NoAnswer;
        }

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            Thread.Sleep(150);
            // null = the XAE did not answer the read in time: still working on the text.
            if (ReadText(box) is not { } now) continue;
            // Cleared by the editor. The Return itself may leave a bare line break in the multi-line box.
            if (now.Trim().Length == 0)
            {
                SetText(box, string.Empty);
                return SafetyCommandOutcome.Accepted;
            }
            // The handler ran and kept the text (the Return added a line break to it).
            if (!string.Equals(now, text, StringComparison.Ordinal))
            {
                SetText(box, string.Empty);
                return SafetyCommandOutcome.Rejected;
            }
        }
        return SafetyCommandOutcome.NoAnswer;
    }

    private static bool SetText(IntPtr hwnd, string text) =>
        SendMessageTimeoutString(hwnd, WM_SETTEXT, IntPtr.Zero, text, SMTO_ABORTIFHUNG, 2000, out _) != IntPtr.Zero;

    // null when the window did not answer within the timeout (busy XAE), else its text.
    private static string? ReadText(IntPtr hwnd)
    {
        if (SendMessageTimeoutInt(hwnd, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 1000, out IntPtr length) == IntPtr.Zero)
            return null;
        var sb = new StringBuilder((int)length + 2);
        if (SendMessageTimeoutText(hwnd, WM_GETTEXT, (IntPtr)sb.Capacity, sb, SMTO_ABORTIFHUNG, 1000, out _) == IntPtr.Zero)
            return (int)length == 0 ? string.Empty : null;
        return sb.ToString();
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        _ = GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
