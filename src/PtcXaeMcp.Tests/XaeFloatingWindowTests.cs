using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// Undocked tool and document windows are not dialogs; everything that may be one stays listed. The window
/// properties are those measured live (see <see cref="XaeFloatingWindow"/>).
/// </summary>
public class XaeFloatingWindowTests
{
    private const string Wpf = "HwndWrapper[DefaultDomain;;4811a083-70e9-4d15-be02-f86b8d843e13]";
    private const string WinForms = "WindowsForms10.Window.8.app.0.be6c52_r3_ad1";
    private static readonly IntPtr Main = (IntPtr)0x5B04AE;
    private static readonly IntPtr FloatingDocument = (IntPtr)0x17043C;

    private static bool IsCandidate(IntPtr owner, string className, string uiaClass) =>
        PromptWindowReader.IsCandidate((IntPtr)0x3C0492, owner, className, (_, cls) => XaeFloatingWindow.IsDockHost(cls, () => uiaClass));

    [Fact]
    public void AFloatingToolWindow_IsNoCandidate() => Assert.False(IsCandidate(Main, Wpf, "FloatingWindow"));

    [Fact]
    public void AFloatingDocumentWindow_WithoutOwner_IsNoCandidate() => Assert.False(IsCandidate(IntPtr.Zero, Wpf, "FloatingWindow"));

    [Theory]
    [InlineData(Wpf, "Window")]              // shell dialogs: save prompt, new project
    [InlineData(Wpf, "")]                    // UI Automation gave no answer: a dialog is never lost
    [InlineData(Wpf, "FloatingWindowDialog")]
    [InlineData(WinForms, "FloatingWindow")] // only the shell's WPF host counts
    [InlineData("#32770", "FloatingWindow")]
    public void AnOwnedWindowThatIsNoDockHost_StaysACandidate(string className, string uiaClass) =>
        Assert.True(IsCandidate(Main, className, uiaClass));

    [Fact]
    public void ADialogOwnedByAFloatingWindow_StaysACandidate() => Assert.True(IsCandidate(FloatingDocument, "#32770", "#32770"));

    [Fact]
    public void AnOwnerlessMessageBox_StaysACandidate_WithoutAskingUiAutomation() =>
        Assert.True(PromptWindowReader.IsCandidate((IntPtr)0x1F089E, IntPtr.Zero, "#32770",
            (_, _) => throw new InvalidOperationException("not needed for a message box")));

    [Fact]
    public void UiAutomation_IsAskedForWpfWindowsOnly() =>
        Assert.False(XaeFloatingWindow.IsDockHost(WinForms, () => throw new InvalidOperationException("not a WPF window")));

    [Fact]
    public void ANonModalDialog_IsListedAsNotBlocking_AndMayBeAnswered()
    {
        var dialog = new PromptWindow((IntPtr)0x7A, 42, Main, WinForms, "Hinweis", ["Vorgang abgeschlossen."], [new PromptButton("OK", (IntPtr)0x7B)]);

        var view = Assert.Single(XaeDialogInspector.View([dialog], _ => true));

        Assert.False(view.Blocking);
        Assert.True(Assert.Single(view.Buttons).Enabled);
        Assert.Null(XaeDialogInspector.Refusal(view, "OK"));
    }

    [Fact]
    public void ChooseMainWindow_SkipsAFloatingDocumentWindowOnTop()
    {
        (IntPtr, IntPtr, string, bool)[] windows = [(FloatingDocument, IntPtr.Zero, Wpf, true), (Main, IntPtr.Zero, Wpf, true)];

        Assert.Equal(Main, XaeWindowScope.ChooseMainWindow(windows, (hwnd, _) => hwnd == FloatingDocument));
    }

    [Fact]
    public void ABorderShadowOfThe32BitShell_IsNoDialog_NoBlocker_AndNotTheMainWindow()
    {
        const string glow = "VisualStudioGlowWindow";
        Assert.False(IsCandidate(Main, glow, glow));

        // Its owner is disabled while a dialog is open; the dialog blocks, the shadow does not.
        var shadow = new XaeWindowInfo((IntPtr)0x82069A, 42, glow, "", true, true, Main, OwnerEnabled: false, []);
        var options = new XaeWindowInfo((IntPtr)0x3C0310, 42, "#32770", "Optionen", true, true, Main, OwnerEnabled: false, []);
        var pids = new HashSet<uint> { 42 };
        Assert.False(XaeModalProbe.IsBlocking(shadow, pids, selfPid: 7));
        Assert.Equal("Optionen", XaeModalProbe.Select([shadow, options], pids, selfPid: 7));

        // Z-order as measured: floating document, its shadow, main window.
        (IntPtr, IntPtr, string, bool)[] windows =
            [(FloatingDocument, IntPtr.Zero, Wpf, true), ((IntPtr)0x8304F2, IntPtr.Zero, glow, true), (Main, IntPtr.Zero, Wpf, true)];
        Assert.Equal(Main, XaeWindowScope.ChooseMainWindow(windows, (hwnd, _) => hwnd == FloatingDocument));
    }

    [Fact]
    public void ChooseMainWindow_WithASingleCandidate_DoesNotAsk() =>
        Assert.Equal(Main, XaeWindowScope.ChooseMainWindow([(Main, IntPtr.Zero, Wpf, true)],
            (_, _) => throw new InvalidOperationException("only one window qualifies")));
}
