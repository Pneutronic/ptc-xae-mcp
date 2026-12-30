using PtcXaeMcp.WinForms.Localization;
using PtcXaeMcp.WinForms.Mcp;
using PtcXaeMcp.WinForms.Theme;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.WinForms.Views;

// I/O forces in the Approvals view: the release popup, the state line with the remaining time, and the buttons. The popup's
// OK and the Extend button are the ONLY callers of IoForceCoordinator.Approve / Extend (no MCP binding; pinned by a source
// test). "Release all" does not take the dispatcher lock, so a running call cannot delay it.
internal sealed partial class ApprovalsView
{
    private readonly HashSet<string> _openForcePopups = new(StringComparer.Ordinal);
    private Action<IoForceRequest>? _onForceRequested;
    private TableLayoutPanel _pnlIoForce = null!;
    private Label _lblIoForceState = null!;
    private Button _btnIoForceReleaseAll = null!;
    private Button _btnIoForceExtend = null!;
    private Button _btnIoForceChecked = null!;

    /// <summary>A bar above the other rows, shown only while there is a window, a force or a problem.</summary>
    private TableLayoutPanel BuildIoForceBar()
    {
        _btnIoForceReleaseAll = new Button
        {
            Name = "_btnIoForceReleaseAll",
            Text = Loc.Get("ioforce.button.release_all"),
            AutoSize = true,
            MinimumSize = new Size(180, 36),
            BackColor = ThemeManager.Palette.Error,
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold),
            Tag = "danger",
        };
        _btnIoForceExtend = new Button { Name = "_btnIoForceExtend", Text = Loc.Get("ioforce.button.extend"), AutoSize = true, MinimumSize = new Size(90, 29) };
        _btnIoForceChecked = new Button { Name = "_btnIoForceChecked", Text = Loc.Get("ioforce.button.checked"), AutoSize = true, MinimumSize = new Size(90, 29) };
        _lblIoForceState = new Label
        {
            Name = "_lblIoForceState",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 4),
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0) };
        buttons.Controls.AddRange([_btnIoForceReleaseAll, _btnIoForceExtend, _btnIoForceChecked]);

        _pnlIoForce = new TableLayoutPanel
        {
            Name = "_pnlIoForce",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Dock = DockStyle.Top,
            Padding = new Padding(0, 0, 0, 8),
            Visible = false,
        };
        _pnlIoForce.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _pnlIoForce.Controls.Add(_lblIoForceState, 0, 0);
        _pnlIoForce.Controls.Add(buttons, 0, 1);
        Resize += (_, _) => _lblIoForceState.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 8), 0);
        return _pnlIoForce;
    }

    private void ApplyIoForceLanguage()
    {
        _btnIoForceReleaseAll.Text = Loc.Get("ioforce.button.release_all");
        _btnIoForceExtend.Text = Loc.Get("ioforce.button.extend");
        _btnIoForceChecked.Text = Loc.Get("ioforce.button.checked");
        RefreshIoForce();
    }

    private void AttachIoForce(ServerHost host)
    {
        _onForceRequested = OnIoForceRequested;
        host.IoForce.RequestRaised += _onForceRequested;
        host.IoForce.StateChanged += _onStateChanged;
        _btnIoForceReleaseAll.Click += async (_, _) =>
            await RunIbnAsync(() => host.IoForce.Lock("released by the operator"), "ioforce.last.released", "ioforce.last.release_failed");
        _btnIoForceExtend.Click += (_, _) => { host.IoForce.Extend(); RefreshIbnState(); };
        _btnIoForceChecked.Click += (_, _) =>
        {
            // The statement "nothing is forced any more" is the human's: ask once, with No as the default.
            if (MessageBox.Show(_owner, Loc.Get("ioforce.checked.question"), Loc.Get("ioforce.title"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!host.IoForce.AcknowledgeLeftovers()) ShowLastAction(Loc.Get("ioforce.last.checked_failed"), isError: true);
            RefreshIbnState();
        };
        RefreshIoForce();
    }

    private void DetachIoForce(ServerHost host)
    {
        if (_onForceRequested is not null) host.IoForce.RequestRaised -= _onForceRequested;
        host.IoForce.StateChanged -= _onStateChanged;
    }

    /// <summary>A request waiting for its answer, plus one for forces that need a human.</summary>
    private int PendingIoForceCount()
    {
        if (_host is null) return 0;
        var ids = new HashSet<string>(_openForcePopups, StringComparer.Ordinal);
        if (_host.IoForce.PendingRequest is { } pending) ids.Add(pending.Id);
        bool needsHuman = _host.IoForce.JournalError is not null
            || _host.IoForce.ActiveSnapshot().Any(f => f.Leftover || f.ReleaseError is not null);
        return ids.Count + (needsHuman ? 1 : 0);
    }

    private void RefreshIoForce()
    {
        if (IsDisposed || _host is null) return;
        var forces = _host.IoForce.ActiveSnapshot();
        var window = _host.IoForce.OpenWindow;
        string? journalError = _host.IoForce.JournalError;
        var state = IoForceText.State(window, forces, journalError, DateTime.UtcNow);
        _pnlIoForce.Visible = state is not null;
        if (state is not { } s) return;
        _lblIoForceState.Text = s.Text;
        _lblIoForceState.ForeColor = s.Error ? ThemeManager.Palette.Error : ThemeManager.Palette.Warn;
        _btnIoForceExtend.Visible = window is not null;
        _btnIoForceChecked.Visible = journalError is not null || forces.Any(f => f.Leftover);
    }

    private void OnIoForceRequested(IoForceRequest request)
    {
        _post(() =>
        {
            if (IsDisposed || _host is null) return;
            _openForcePopups.Add(request.Id);
            DialogResult answer;
            try
            {
                RefreshIbnState();
                if (_owner is Form { WindowState: FormWindowState.Minimized } form)
                    form.WindowState = FormWindowState.Normal;
                using var dialog = new IoForceConfirmDialog(request, () => _host.IoForce.PendingRequest?.Id == request.Id);
                answer = dialog.ShowDialog(_owner);
            }
            finally
            {
                _openForcePopups.Remove(request.Id);
            }

            if (answer == DialogResult.OK)
            {
                bool open = _host.IoForce.Approve(request.Id);
                ShowLastAction(Loc.Get(open ? "ioforce.last.approved" : "ioforce.last.approve_failed"), isError: !open);
            }
            else if (_host.IoForce.Deny(request.Id))
            {
                ShowLastAction(Loc.Get("ioforce.last.denied"), isError: false);
            }
            RefreshIbnState();
        });
    }
}
