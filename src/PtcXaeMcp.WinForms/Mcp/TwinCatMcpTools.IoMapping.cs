using PtcXaeMcp.WinForms.Security;
using PtcXaeMcp.WinForms.TwinCat;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace PtcXaeMcp.WinForms;

internal sealed partial class TwinCatMcpTools
{
    [McpServerTool(Name = "twincat_link_variables", ReadOnly = false, Destructive = true)]
    [Description("Link two TwinCAT variables given by their tree paths and save the project. " +
                 "Needs an open solution. I/O paths (TIID^...): twincat_get_fieldbus_topology. PLC variables (AT %I*/%Q*): " +
                 "'TIPC^<PLC>^<PLC> Instance^<task reference> Inputs|Outputs^<symbol>', e.g. " +
                 "'TIPC^PLC^PLC Instance^PlcTask Inputs^MAIN.bVar'; <task reference> is the name of the task reference in the PLC " +
                 "project, not of the system task. The nodes need a build (twincat_build_plc), for a new PLC project also " +
                 "twincat_plc_refresh_contexts. A refused link names the cause: type, bit size and direction of both variables, " +
                 "a path that does not resolve (with the deepest part that does and its children), or a path that is not a variable. " +
                 "Devices with slot modules (e.g. EP6228 and other MDP boxes) have a 'Module n (...)' node between box and PDO: " +
                 "'TIID^...^Box 1 (EP6228-0042)^Module 2 (DeviceState Inputs)^DeviceState Inputs^State Ch1'.")]
    public string LinkVariables(
        [Description("Tree path of the first variable, e.g. 'TIPC^PLC^PLC Instance^PlcTask Inputs^MAIN.bVar'.")] string variable1TreePath,
        [Description("Tree path of the second variable, e.g. 'TIID^Device 1 (EtherCAT)^Box 1^Channel 1'.")] string variable2TreePath,
        [Description("Bit offset in the first variable (default 0).")] int bitOffset1 = 0,
        [Description("Bit offset in the second variable (default 0).")] int bitOffset2 = 0,
        [Description("Bits to link; 0 = smaller size of both variables (default 0).")] int size = 0,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_link_variables",
            new { variable1TreePath, variable2TreePath, bitOffset1, bitOffset2, size }, () =>
            bridge.Dispatcher.Run(() =>
                new IoMappingCoordinator(bridge.Dispatcher.Session).LinkVariables(
                    variable1TreePath ?? "", variable2TreePath ?? "", bitOffset1, bitOffset2, size)), cancellationToken);

    [McpServerTool(Name = "twincat_unlink_variables", ReadOnly = false, Destructive = true)]
    [Description("Remove a variable link, or all links of one variable, and save the project. " +
                 "Needs an open solution.")]
    public string UnlinkVariables(
        [Description("Tree path of the first variable.")] string variable1TreePath,
        [Description("Tree path of the second variable. Empty = remove ALL links of variable1TreePath.")] string variable2TreePath = "",
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_unlink_variables", new { variable1TreePath, variable2TreePath },
            () => bridge.Dispatcher.Run(() =>
                new IoMappingCoordinator(bridge.Dispatcher.Session).UnlinkVariables(variable1TreePath ?? "", variable2TreePath ?? "")), cancellationToken);

    [McpServerTool(Name = "twincat_get_mapping_info", ReadOnly = false, Destructive = true)]
    [Description("Export all variable mappings (links) as VarLinks XML to a file. " +
                 "Overwrites an existing file at the target. Does not change the project. Needs an open solution.")]
    public string GetMappingInfo(
        [Description("Absolute path of the XML file (directory must exist). Omit for Mappings.xml next to the .sln.")] string? outputPath = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_get_mapping_info", new { outputPath }, () =>
            bridge.Dispatcher.Run(() =>
                McpPathGuard.CheckOptionalFile(outputPath, bridge.Dispatcher.Session, "outputPath")
                ?? new IoMappingCoordinator(bridge.Dispatcher.Session).GetMappingInfo(outputPath)), cancellationToken);

    [McpServerTool(Name = "twincat_set_device_disabled", ReadOnly = false, Destructive = true)]
    [Description("Enable or disable a TwinCAT I/O device by its tree path and save the project. " +
                 "Needs an open solution. The XAE's Simulation Mode of the device is a separate switch this tool does " +
                 "not change; when the saved project has it on, enabling answers [Warn].")]
    public string SetDeviceDisabled(
        [Description("Tree path of the I/O device, e.g. 'TIID^Device 1 (EtherCAT)'. " +
                     "From twincat_get_fieldbus_topology.")] string treePath,
        [Description("true to disable the device, false to enable it.")] bool disabled,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_set_device_disabled",
            new { treePath, disabled }, () =>
            bridge.Dispatcher.Run(() =>
                new IoMappingCoordinator(bridge.Dispatcher.Session).SetDeviceDisabled(treePath, disabled)), cancellationToken);
}
