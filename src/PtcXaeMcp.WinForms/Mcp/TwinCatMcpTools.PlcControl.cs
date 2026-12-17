using PtcXaeMcp.WinForms.TwinCat;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace PtcXaeMcp.WinForms;

internal sealed partial class TwinCatMcpTools
{
    [McpServerTool(Name = "twincat_plc_start", ReadOnly = false, Destructive = true)]
    [Description("Start the PLC runtime (RUN) over ADS. " +
                 "Use after twincat_login mode=download, which leaves the PLC in STOP; unlike twincat_restart_runtime it keeps " +
                 "the downloaded program instead of reloading the old boot project. Reads the state back, so a command " +
                 "without effect is reported as a failure.")]
    public string PlcStart(
        [Description("Target AmsNetId, or \"project\" for the open project's target (twincat_set_target). Default: the local NetId.")] string? amsNetId = null,
        [Description("ADS port of the PLC runtime. Default 851 (first PLC).")] int adsPort = 851,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_plc_start", new { amsNetId, adsPort }, () =>
            bridge.Dispatcher.Run(() =>
                new PlcControlCoordinator(bridge.Dispatcher.Session).PlcStart(amsNetId, adsPort)), cancellationToken);

    [McpServerTool(Name = "twincat_plc_stop", ReadOnly = false, Destructive = true)]
    [Description("Stop the PLC runtime over ADS; on a real machine this stops the process. " +
                 "Reads the state back and reports the actual runtime state.")]
    public string PlcStop(
        [Description("Target AmsNetId, or \"project\" for the open project's target (twincat_set_target). Default: the local NetId.")] string? amsNetId = null,
        [Description("ADS port of the PLC runtime. Default 851 (first PLC).")] int adsPort = 851,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_plc_stop", new { amsNetId, adsPort }, () =>
            bridge.Dispatcher.Run(() =>
                new PlcControlCoordinator(bridge.Dispatcher.Session).PlcStop(amsNetId, adsPort)), cancellationToken);

    [McpServerTool(Name = "twincat_activate_boot_project", ReadOnly = false, Destructive = true)]
    [Description("Write the current program as the PLC boot project ('Activate Boot Project'). " +
                 "Without it a download lives in RAM only and the next power cycle loads the previous boot project. Works " +
                 "online or offline. dryRun (default) changes nothing and is safe on a running plant. With dryRun=false the " +
                 "result lists the rewritten _Boot files and fails if no boot application (*.app) was produced. " +
                 "Needs an open solution.")]
    public string ActivateBootProject(
        [Description("true (default) only probes and changes nothing; false writes the boot project.")] bool dryRun = true,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_activate_boot_project", new { dryRun }, () =>
            bridge.Dispatcher.Run(() =>
                new PlcControlCoordinator(bridge.Dispatcher.Session).ActivateBootProject(dryRun)), cancellationToken);

    [McpServerTool(Name = "twincat_plc_boot_autostart", ReadOnly = false, Destructive = false)]
    [Description("Read or set 'Autostart Boot Project' of one PLC project. " +
                 "(ITcPlcProject.BootProjectAutostart.) " +
                 "Without it the PLC sits in STOP after every activation and needs twincat_plc_start. enable omitted only " +
                 "reads; a change is read back and the solution saved (Save All), and takes effect on the target with the " +
                 "next twincat_activate_config. Needs an open solution.")]
    public string PlcBootAutostart(
        [Description("PLC by name or project name, e.g. 'Plc2'. Default: the first PLC project.")] string? plcProjectName = null,
        [Description("true / false to set; omit to read only.")] bool? enable = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_plc_boot_autostart", new { plcProjectName, enable }, () =>
            bridge.Dispatcher.Run(() =>
                new PlcControlCoordinator(bridge.Dispatcher.Session).BootAutostart(plcProjectName, enable)), cancellationToken);
}
