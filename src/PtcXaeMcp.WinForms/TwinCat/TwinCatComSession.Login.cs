namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    // ---- Login (PLC online) — feature/plc-login --------------------------------
    //
    // Symmetric to LogoutPlc() in TwinCatComSession.Logout.cs.
    // Primary path: the PLC Login DTE command (name contains "Loginto"),
    // discovered dynamically so locale/suffix changes are irrelevant.
    //   Online  ⟺ Logout command IsAvailable (probe via FindPlcLogoutCommand)
    //   Offline ⟺ Login  command IsAvailable (probe via FindPlcLoginCommand)
    //
    // Precheck (issue #148, LIVE-4): the state comes from the LOGOUT command only
    // (PlcOnlineInference). Logout available ⇒ already online (idempotent success);
    // Login AND Logout disabled ⇒ no reachable target — an honest failure, never
    // "already online"; an unreadable flag ⇒ unknown — never success.
    // The Win32 LoginDialogWatcher is started before ExecuteCommand so it is
    // polling when XAE raises the 3-way modal (online-change / download /
    // without-changes). The watcher also handles first-download and
    // overwrite-running confirmations.
    //
    // Legacy fallback for older TC where the DTE command is absent:
    //   ConsumeXml("<LoginCmd>true</LoginCmd>") on the PLC source-project node.

    private static PlcOnlineCommand? FindPlcLoginCommand(dynamic dte) =>
        FindPlcCommandContaining(dte, "Loginto");

    // Each step retries only itself (see LogoutPlc): a retry of the whole login after the Login
    // command had run could execute it a second time — a second, unrequested download.
    public LoginPlcResult LoginPlc(LoginMode mode, bool allowDownloadFallback = false, string? plcProjectName = null, bool updateBootProject = true)
    {
        if (!string.IsNullOrWhiteSpace(plcProjectName))
            return LoginPlcProject(mode, allowDownloadFallback, plcProjectName.Trim(), updateBootProject);

        var (dteObj, loginCmd, logoutBefore, mainWindow) = ComBusyRetry.Run<(object, PlcOnlineCommand?, PlcOnlineCommand?, IntPtr)>(() =>
        {
            dynamic d = GetActiveTcDte();
            return ((object)d, FindPlcLoginCommand(d), FindPlcLogoutCommand(d), TryGetXaeMainWindow(d));
        }, OpenTimeout);
        dynamic dte = dteObj;

        // ── Primary: PLC Login DTE command ────────────────────────────────────
        if (loginCmd is { } lc)
        {
            switch (PlcOnlineInference.BeforeLogin(lc.Available, logoutBefore?.Available))
            {
                case LoginPrecheck.AlreadyOnline:
                    return new LoginPlcResult(
                        Success: true,
                        Mode: mode.ToString(),
                        DialogHandled: "none",
                        IsOnlineNow: true,
                        RunState: ComBusyRetry.Run(() => DetermineRunState(dteObj), OpenTimeout),
                        Message: $"PLC already online (Logout command '{logoutBefore!.Value.Name}' is available) — no-op.");
                case LoginPrecheck.NoTarget:
                    return new LoginPlcResult(
                        Success: false,
                        Mode: mode.ToString(),
                        DialogHandled: "none",
                        IsOnlineNow: false,
                        RunState: null,
                        Message: $"[Error] Cannot log in: both the PLC Login command '{lc.Name}' and the Logout " +
                                 "command are disabled — the XAE is Offline and no login is possible (no reachable " +
                                 "target runtime, or the PLC project is not built/activated). Check the target " +
                                 "(twincat_set_target / twincat_activate_config) and retry.");
                case LoginPrecheck.Unknown:
                    return new LoginPlcResult(
                        Success: false,
                        Mode: mode.ToString(),
                        DialogHandled: "none",
                        IsOnlineNow: null,
                        RunState: null,
                        Message: $"[Error] Cannot log in: the PLC online state is unknown (IsAvailable of the " +
                                 $"Login command '{lc.Name}' or of the Logout command could not be read).");
            }

            // The watcher stays up until the state has settled: confirmations after the 3-way modal
            // (first download, replace the running application) can come seconds later.
            var watcher = new Win32DialogAutomation.LoginDialogWatcher(mode, allowDownloadFallback, mainWindow, updateBootProject);
            PlcOnlineSettled after;
            watcher.Start();
            try
            {
                // A call the XAE rejects did not run, so retrying the call alone is safe.
                ComBusyRetry.Run(() => { dte.ExecuteCommand(lc.Name); }, OpenTimeout);
                // Verify: Logout command available ⟺ now online.
                after = PlcOnlineSettle.Wait(
                    OnlineFlagsProbe(dteObj, lc.Name, logoutBefore!.Value.Name),   // Proceed: the Logout flag was read
                    expectOnline: true, LoginSettleTimeout, minWaitForOther: TimeSpan.FromSeconds(5), SettleInterval);
            }
            finally
            {
                watcher.Stop();
            }

            bool? nowOnline = after.Online;
            string runState = nowOnline == true ? ComBusyRetry.Run(() => DetermineRunState(dteObj), OpenTimeout) : "unknown";

            return new LoginPlcResult(
                Success: nowOnline == true,
                Mode: mode.ToString(),
                DialogHandled: watcher.DialogHandled,
                IsOnlineNow: nowOnline,
                RunState: runState,
                Message: nowOnline == true
                    ? $"PLC logged in via '{lc.Name}' (mode: {mode}) — now online. Run state: {runState}."
                    : $"[Error] Login command '{lc.Name}' executed but the PLC is not online afterwards " +
                      $"(online state: {(nowOnline is null ? "unknown" : "offline")}; dialog: {watcher.DialogHandled})." +
                      (watcher.DialogHandled.Contains(Win32DialogAutomation.RefusedOnlineChange, StringComparison.Ordinal)
                          ? " Online change was not possible; pass allowDownloadFallback=true to accept a full download (stops the PLC)."
                          : "") +
                      (watcher.DialogHandled.Contains(Win32DialogAutomation.RefusedReplaceRunningApp, StringComparison.Ordinal)
                          ? " The running application must be replaced by a full download: use mode=download or " +
                            "allowDownloadFallback=true (a download replaces and restarts the running application)."
                          : ""));
        }

        return ComBusyRetry.Run(() => LegacyLogin(dteObj, mode), OpenTimeout);
    }

    // Issue #135: the DTE Login command logs in to the XAE's ACTIVE PLC project only (in a solution with PLCs on 851
    // and 852 a login "to 852" went to 851). Each PLC source-project node carries its own OnlineSettings
    // (LoggedIn, PlcAppState, Commands/LoginCmd; live on TC 3.1.4026.22), so the named PLC is logged in through
    // ConsumeXml on its node, with the same dialog watcher, and the result is read from that node's LoggedIn.
    private LoginPlcResult LoginPlcProject(LoginMode mode, bool allowDownloadFallback, string plcProjectName, bool updateBootProject)
    {
        object nodeObj;
        PlcProjectIdentity id;
        IntPtr mainWindow;
        try
        {
            (nodeObj, id, mainWindow) = ComBusyRetry.Run<(object, PlcProjectIdentity, IntPtr)>(() =>
            {
                dynamic d = GetActiveTcDte();
                var (instanceNode, nested) = RequirePlcProjectNodes((object)d, plcProjectName);
                return (nested, IdentityOf(instanceNode, nested), TryGetXaeMainWindow(d));
            }, OpenTimeout);
        }
        catch (InvalidOperationException ex) when (ComCall.NotBusy(ex))
        {
            return new LoginPlcResult(false, mode.ToString(), "none", null, null, $"[Error] {ex.Message}");
        }
        string target = $"PLC project '{id.ProjectName}' ({id.InstanceName}{(id.AdsPort is { } p ? $", ADS port {p}" : "")})";

        PlcProjectOnlineState before = ComBusyRetry.Run(() => ReadOnlineState(nodeObj), OpenTimeout);
        if (before.LoggedIn == true)
            return new LoginPlcResult(true, mode.ToString(), "none", true, before.AppState,
                $"{target} is already logged in (application state {before.AppState ?? "unknown"}) — no-op.");

        var watcher = new Win32DialogAutomation.LoginDialogWatcher(mode, allowDownloadFallback, mainWindow, updateBootProject);
        PlcProjectOnlineState after = before;
        watcher.Start();
        try
        {
            // A call the XAE rejects did not run, so retrying the call alone is safe.
            ComBusyRetry.Run(() => { ((dynamic)nodeObj).ConsumeXml(PlcProjectOnlineState.LoginXml); }, OpenTimeout);
            var deadline = DateTime.UtcNow + LoginSettleTimeout;
            while (DateTime.UtcNow < deadline)
            {
                after = ComBusyRetry.Run(() => ReadOnlineState(nodeObj), OpenTimeout);
                if (after.LoggedIn == true) break;
                Thread.Sleep(SettleInterval);
            }
            // LoggedIn turns true before the application state is read in (live: "None" first, "Run" a moment later).
            var stateDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (after.LoggedIn == true && after.AppState is null or "None" && DateTime.UtcNow < stateDeadline)
            {
                Thread.Sleep(SettleInterval);
                after = ComBusyRetry.Run(() => ReadOnlineState(nodeObj), OpenTimeout);
            }
        }
        finally
        {
            watcher.Stop();
        }

        bool online = after.LoggedIn == true;
        return new LoginPlcResult(
            Success: online,
            Mode: mode.ToString(),
            DialogHandled: watcher.DialogHandled,
            IsOnlineNow: after.LoggedIn,
            RunState: after.AppState,
            Message: online
                ? $"Logged in to {target} (mode: {mode}) — now online. Application state: {after.AppState ?? "unknown"}."
                : $"[Error] Login to {target} was sent but the project is not logged in afterwards " +
                  $"(LoggedIn: {(after.LoggedIn is null ? "unreadable" : "false")}; dialog: {watcher.DialogHandled})." +
                  (watcher.DialogHandled.Contains(Win32DialogAutomation.RefusedOnlineChange, StringComparison.Ordinal)
                      ? " Online change was not possible; pass allowDownloadFallback=true to accept a full download (stops the PLC)."
                      : "") +
                  " Is the configuration activated on the target (twincat_activate_config)?");
    }

    private static PlcProjectOnlineState ReadOnlineState(object nested) =>
        PlcProjectOnlineState.Parse(ComCall.ReadProp<string?>(() => (string)((dynamic)nested).ProduceXml(false), null));

    private static PlcProjectIdentity IdentityOf(object instanceNode, object nested) =>
        new(NameOf(instanceNode), NameOf(nested),
            PlcProjectIdentity.ParseAdsPort(ComCall.ReadProp<string?>(() => (string)((dynamic)instanceNode).ProduceXml(false), null)));

    // The TIPC^<plc> node and its source-project node for a PLC or project name; null name = the first PLC.
    private static (object Instance, object Nested) RequirePlcProjectNodes(object dteObj, string? plcProjectName)
    {
        dynamic dte = dteObj;
        string? instance = ResolvePlcInstanceName(plcProjectName);
        var seen = new List<string>();
        dynamic? projects = ComCall.ReadProp<object?>(() => dte.Solution.Projects, null);
        int count = projects is null ? 0 : ComCall.ReadProp(() => (int)projects.Count, 0);
        for (int i = 1; i <= count; i++)
        {
            object? sysObj = ComCall.ReadProp<object?>(() => ((dynamic)projects!.Item(i)).Object as object, null);
            if (sysObj is null) continue;
            object? tipc = (object?)LookupTreeItemOrNull(sysObj, "TIPC");
            if (tipc is null) continue;
            foreach (object plcNode in (List<object>)Children(tipc))
            {
                string name = NameOf(plcNode);
                seen.Add(name);
                if (instance is not null && !string.Equals(name, instance, StringComparison.OrdinalIgnoreCase)) continue;
                object? nested = ComCall.ReadProp<object?>(() => ((dynamic)plcNode).NestedProject, null);
                if (nested is not null) return (plcNode, nested);
            }
        }
        throw new InvalidOperationException(seen.Count == 0
            ? "No PLC project under TIPC — open a solution with a PLC first."
            : $"PLC project '{plcProjectName}' has no loaded source project (PLCs: {string.Join(", ", seen)}).");
    }

    public PlcProjectIdentity ResolvePlcProject(string plcProjectName) => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        var (instanceNode, nested) = RequirePlcProjectNodes((object)dte, plcProjectName);
        return IdentityOf(instanceNode, nested);
    }, OpenTimeout);

    // Issue #135: BootProjectAutostart lives on ITcPlcProject, the TIPC^<plc> node (live on TC 3.1.4026.22:
    // FixturePlc True, a new PLC project False). Without it the PLC stays in STOP after every activation.
    public PlcBootAutostartResult PlcBootAutostart(string? plcProjectName, bool? enable) => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        var (instanceNode, nested) = RequirePlcProjectNodes((object)dte, plcProjectName);
        PlcProjectIdentity id = IdentityOf(instanceNode, nested);
        bool? before = ComCall.ReadProp<bool?>(() => (bool)((dynamic)instanceNode).BootProjectAutostart, null);
        if (before is null)
            return new PlcBootAutostartResult(id.InstanceName, id.AdsPort, null, null, false,
                $"[Error] BootProjectAutostart is not readable on '{id.InstanceName}' (ITcPlcProject).");
        if (enable is null || enable == before)
            return new PlcBootAutostartResult(id.InstanceName, id.AdsPort, before, before, false,
                enable is null ? "read" : "unchanged");

        object node = instanceNode;
        try { ((dynamic)node).BootProjectAutostart = enable.Value; }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            return new PlcBootAutostartResult(id.InstanceName, id.AdsPort, before, before, false,
                $"[Error] Setting BootProjectAutostart on '{id.InstanceName}' was refused: {ex.Message}");
        }
        // #171 audit: the setter is not replayed; the read-back is its own busy scope.
        bool? after = AfterMutation<bool?>(() =>
        {
            SaveAll();
            var (fresh, _) = RequirePlcProjectNodes((object)GetActiveTcDte(), id.InstanceName);
            return ComCall.ReadProp<bool?>(() => (bool)((dynamic)fresh).BootProjectAutostart, null);
        });
        return new PlcBootAutostartResult(id.InstanceName, id.AdsPort, before, after, after != before,
            after == enable ? "set" : $"[Error] BootProjectAutostart reads back {after?.ToString() ?? "unreadable"} after writing {enable}.");
    }, OpenTimeout);

    private LoginPlcResult LegacyLogin(object dteObj, LoginMode mode)
    {
        dynamic dte = dteObj;
        // ── Legacy fallback (older TC without the DTE command) ────────────────
        dynamic? plcNode = FindPlcSourceProjectNode(dte);
        if (plcNode is null)
            return new LoginPlcResult(
                Success: false, Mode: mode.ToString(), DialogHandled: "none",
                IsOnlineNow: null, RunState: null,
                Message: "[Error] No PLC source project node found; cannot log in.");

        try
        {
            plcNode.ConsumeXml("<LoginCmd>true</LoginCmd>");
        }
        catch (Exception ex) when (ComCall.NotBusy(ex)) {
            return new LoginPlcResult(
                Success: false, Mode: mode.ToString(), DialogHandled: "none",
                IsOnlineNow: null, RunState: null,
                Message: $"[Error] ConsumeXml(<LoginCmd>) failed: {ex.Message}");
        }

        Thread.Sleep(800);
        bool? isOnlineNow = null;
        try { var lc2 = FindPlcLogoutCommand(dte); isOnlineNow = lc2?.Available; } catch (Exception comEx) when (ComCall.NotBusy(comEx)) { }

        return new LoginPlcResult(
            Success: isOnlineNow == true,
            Mode: mode.ToString(),
            DialogHandled: "ConsumeXml-fallback",
            IsOnlineNow: isOnlineNow,
            RunState: isOnlineNow == true ? DetermineRunState(dte) : null,
            Message: isOnlineNow == true
                ? $"PLC logged in via ConsumeXml fallback (mode: {mode}) — now online."
                : "[Error] ConsumeXml(<LoginCmd>) sent but PLC online state could not be confirmed.");
    }

    // Best-effort: try to read run state from DTE debugger mode.
    // Returns "running" / "stopped" / "unknown" — never throws.
    private static string DetermineRunState(dynamic dte)
    {
        try
        {
            int debugMode = (int)dte.Debugger.CurrentMode;
            // VS Shell: 1=Design, 2=Break, 3=Run; TwinCAT re-uses Run=3 for
            // PLC running. After a Download login the PLC is in STOP → Break(2)
            // or Design(1) while the runtime is online.
            return debugMode == 3 ? "running" : debugMode == 2 ? "stopped" : "unknown";
        }
        catch (Exception comEx) when (ComCall.NotBusy(comEx)) { return "unknown"; }
    }
}
