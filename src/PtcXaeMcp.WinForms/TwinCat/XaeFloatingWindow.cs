using System.Windows.Automation;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Tells an undocked tool or document window of the XAE from a dialog. From outside both are the same kind of Win32
/// window. Measured live (64-bit and 32-bit shell; Solution Explorer, Output, a text document): the floating window is a
/// <c>HwndWrapper[…]</c> with caption, resizable frame and minimize/maximize boxes, and so is the shell's own "new
/// project" dialog. A tool window is owned by the main window like a dialog, a document window has no owner. While a
/// dialog is open the shell disables the main window and its floating windows, so a floating window then looks like
/// one that blocks. What differs is the class name UI Automation reports for the window: the shell's docking host says
/// <c>FloatingWindow</c>, a dialog <c>Window</c> or a name of its own. The name is a type name, not a translated text.
/// The 32-bit shell also draws the border shadow of its windows with four windows of class
/// <c>VisualStudioGlowWindow</c> each, with the owner of the window they surround.
/// </summary>
internal static class XaeFloatingWindow
{
    private const string DockHostUiaClass = "FloatingWindow";

    /// <summary>True for a border shadow of the 32-bit shell: never a dialog and never the main window.</summary>
    internal static bool IsBorderShadow(string className) =>
        string.Equals(className, "VisualStudioGlowWindow", StringComparison.Ordinal);

    /// <summary>True for a floating docking host. Pure — unit-tested.</summary>
    /// <param name="className">Win32 class name.</param>
    /// <param name="uiaClassName">Class name from UI Automation; read only for a WPF window.</param>
    internal static bool IsDockHost(string className, Func<string> uiaClassName) =>
        className.StartsWith("HwndWrapper", StringComparison.Ordinal) &&
        string.Equals(uiaClassName(), DockHostUiaClass, StringComparison.Ordinal);

    /// <summary>True when <paramref name="hwnd"/> is a floating docking host; false when it cannot be read, so that a
    /// dialog is never lost.</summary>
    public static bool IsDockHost(IntPtr hwnd, string className) => IsDockHost(className, () => UiaClassOf(hwnd));

    private static string UiaClassOf(IntPtr hwnd)
    {
        try { return AutomationElement.FromHandle(hwnd).Current.ClassName ?? string.Empty; }
        catch (Exception) { return string.Empty; } // window vanished or UIA hiccup
    }
}
