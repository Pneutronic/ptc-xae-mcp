using System.Globalization;
using PtcXaeMcp.WinForms.Localization;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.WinForms.Views;

/// <summary>
/// The release popup for a list of I/O channels to force, the ONLY way to open the release window. Same rules as
/// <see cref="IbnConfirmDialog"/> (TopMost, no AcceptButton, focus on Cancel, closes with <see cref="DialogResult.Abort"/>
/// when the request is no longer pending). Release is enabled only after both statements are ticked.
/// </summary>
internal sealed class IoForceConfirmDialog : Form
{
    private readonly DateTime _deadlineUtc;
    private readonly Func<bool> _stillPending;
    private readonly Label _lblCountdown;
    private readonly System.Windows.Forms.Timer _timer;

    public IoForceConfirmDialog(IoForceRequest request, Func<bool> stillPending)
    {
        _deadlineUtc = request.ExpiresUtc;
        _stillPending = stillPending;

        Name = "IoForceConfirmDialog";
        Text = Loc.Get("ioforce.title");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        const int width = 760;
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
        };
        var lblHeadline = new Label
        {
            Text = IoForceText.Headline(request),
            AutoSize = true,
            MaximumSize = new Size(width, 0),
            Font = new Font(Font.FontFamily, 12f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8),
        };
        var txtDetails = new TextBox
        {
            Name = "_txtIoForceDetails",
            Multiline = true,
            ReadOnly = true,
            TabStop = false,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Font = new Font("Consolas", 9.5f),
            Text = IoForceText.Details(request),
            Size = new Size(width, 280),
            Margin = new Padding(0, 0, 0, 8),
        };
        var lblRisk = new Label
        {
            Name = "_lblIoForceRisk",
            Text = Loc.Get("ioforce.risk"),
            AutoSize = true,
            MaximumSize = new Size(width, 0),
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8),
        };
        var chkClear = Check("_chkIoForceClear", "ioforce.check.clear", width);
        var chkMoves = Check("_chkIoForceMoves", "ioforce.check.moves", width);
        _lblCountdown = new Label { AutoSize = true, Margin = new Padding(0, 8, 0, 12) };

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0),
        };
        var btnCancel = new Button
        {
            Name = "_btnIoForceCancel",
            Text = Loc.Get("confirm.button.cancel"),
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(98, 30),
        };
        var btnRelease = new Button
        {
            Name = "_btnIoForceApprove",
            Text = Loc.Get("ioforce.button.approve"),
            DialogResult = DialogResult.OK,
            AutoSize = true,
            MinimumSize = new Size(120, 30),
            Enabled = false,
        };
        EventHandler update = (_, _) => btnRelease.Enabled = chkClear.Checked && chkMoves.Checked;
        chkClear.CheckedChanged += update;
        chkMoves.CheckedChanged += update;
        buttons.Controls.Add(btnCancel);
        buttons.Controls.Add(btnRelease);

        layout.Controls.Add(lblHeadline);
        layout.Controls.Add(txtDetails);
        layout.Controls.Add(lblRisk);
        layout.Controls.Add(chkClear);
        layout.Controls.Add(chkMoves);
        layout.Controls.Add(_lblCountdown);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        CancelButton = btnCancel;   // Esc denies
        ActiveControl = btnCancel;  // no AcceptButton: Enter never releases

        Theme.ThemeManager.ApplyDialog(this);
        _lblCountdown.ForeColor = Theme.ThemeManager.Palette.TextMuted;
        lblRisk.ForeColor = Theme.ThemeManager.Palette.Error;

        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (_, _) => Tick();
        Shown += (_, _) =>
        {
            Activate();
            System.Media.SystemSounds.Exclamation.Play();
            Tick();
            _timer.Start();
        };
        FormClosed += (_, _) => _timer.Dispose();
    }

    private static CheckBox Check(string name, string key, int width) => new()
    {
        Name = name,
        Text = Loc.Get(key),
        AutoSize = true,
        MaximumSize = new Size(width, 0),
        Margin = new Padding(0, 0, 0, 4),
    };

    private void Tick()
    {
        TimeSpan left = _deadlineUtc - DateTime.UtcNow;
        bool pending;
        try { pending = _stillPending(); }
        catch { pending = false; } // cannot tell: close rather than offer a release

        if (left <= TimeSpan.Zero || !pending)
        {
            _timer.Stop();
            DialogResult = DialogResult.Abort;
            return;
        }
        _lblCountdown.Text = Loc.Format("ioforce.countdown", Math.Ceiling(left.TotalSeconds).ToString("0", CultureInfo.InvariantCulture));
    }
}

/// <summary>Texts of the release popup and of the state line, kept out of the controls so they are unit-testable.</summary>
internal static class IoForceText
{
    public static string Headline(IoForceRequest r) =>
        Loc.Format("ioforce.headline", r.OutputCount, r.InputCount, IoForceCoordinator.Window.TotalMinutes.ToString("0", CultureInfo.InvariantCulture));

    public static string Details(IoForceRequest r)
    {
        var lines = new List<string>
        {
            Loc.Format("ioforce.details.target", r.Target),
            Loc.Format("ioforce.details.purpose", OneLine(r.Purpose)),
            Loc.Format("ioforce.details.max", r.MaxOutputs),
            Loc.Format("ioforce.details.hold", IoForceCoordinator.MaxHoldSeconds),
        };
        foreach (var c in r.Channels.OrderByDescending(c => c.IsOutput))
        {
            lines.Add(string.Empty);
            lines.Add($"{Loc.Get(c.IsOutput ? "ioforce.details.output" : "ioforce.details.input")}  {c.Path}");
            lines.Add($"    {c.Article}, {c.DataType}, 0 / 1");
            lines.Add("    " + (c.LinkedTo.Count == 0 ? Loc.Get("ioforce.details.unlinked") : Loc.Format("ioforce.details.linked", string.Join("; ", c.LinkedTo))));
            if (c.Expect is not null) lines.Add("    " + Loc.Format("ioforce.details.expect", OneLine(c.Expect)));
            if (c.InterlockGroup is not null) lines.Add("    " + Loc.Format("ioforce.details.interlock", OneLine(c.InterlockGroup)));
        }
        return string.Join(Environment.NewLine, lines);
    }

    // A client's text must not be able to draw lines of its own into the list.
    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The state line and whether it is an error; null when there is nothing to show.</summary>
    public static (string Text, bool Error)? State(IoForceRequest? window, IReadOnlyList<IoForceEntry> forces, string? journalError, DateTime nowUtc)
    {
        if (journalError is not null) return (Loc.Format("ioforce.state.journal", journalError), true);
        if (forces.FirstOrDefault(f => f.ReleaseError is not null) is { } failed)
            return (Loc.Format("ioforce.state.failed", failed.Path, failed.ReleaseError!), true);
        if (forces.Where(f => f.Leftover).ToArray() is { Length: > 0 } left)
            return (Loc.Format("ioforce.state.leftover", string.Join(", ", left.Select(f => $"{f.Path} = {f.Value} ({f.Target})"))), true);
        if (window is null && forces.Count == 0) return null;
        int remaining = window is null ? 0 : Math.Max(0, (int)Math.Ceiling((window.ExpiresUtc - nowUtc).TotalSeconds));
        string active = forces.Count == 0 ? Loc.Get("ioforce.state.none") : string.Join(", ", forces.Select(f => $"{f.Path} = {f.Value}"));
        return (Loc.Format("ioforce.state.open", remaining, active), false);
    }
}
