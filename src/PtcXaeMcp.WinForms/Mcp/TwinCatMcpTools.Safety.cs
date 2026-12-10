using PtcXaeMcp.WinForms.TwinCat;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace PtcXaeMcp.WinForms;

internal sealed partial class TwinCatMcpTools
{
    // twincat_safety_recon moved to TwinCatMcpToolsDiagnostics (Mcp/TwinCatMcpTools.Diagnostics.cs) —
    // a read-only research spike, registered only with --diagnostics / PTC_XAE_MCP_DIAGNOSTICS=1.

    // ── Production safety tools ───────────────────────────────────────────────

    [McpServerTool(Name = "twincat_safety_list", ReadOnly = true)]
    [Description("List the TwinCAT Safety project's alias devices, groups and user FBs. " +
                 "Read-only, from the .splcproj and .sds files on disk. Alias devices (name = .sds file name): SDSID, " +
                 "AliasDeviceType Type/SubType, IO name, LinkingMode, folder; groups (.sal); user FBs (.ufb).")]
    public string SafetyList(CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_list", null, () =>
            bridge.Dispatcher.Run(() => new SafetyCoordinator(bridge.Dispatcher.Session).List()), cancellationToken);

    [McpServerTool(Name = "twincat_safety_read_io_map", ReadOnly = true)]
    [Description("Read the safe-I/O assignment as three separate fact lists. Read-only. " +
                 "Alias devices (.sds: SDSID, type, IO); channel usage per group (.sal aliasDeviceIoUsage: variable, " +
                 "source/target, sdsId, channel), joined to a device ONLY by sdsId = SDSID; Mappings.xml rows as found, " +
                 "naming a device only when the row carries its SDSID. Nothing is joined by position or guessed.")]
    public string SafetyReadIoMap(CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_read_io_map", null, () =>
            bridge.Dispatcher.Run(() => new SafetyCoordinator(bridge.Dispatcher.Session).ReadIoMap()), cancellationToken);

    [McpServerTool(Name = "twincat_safety_read_program", ReadOnly = true)]
    [Description("Dump the FBD safety logic per group/network from the .sal files. Read-only. " +
                 "FB instances (type + name), input/output port sources/targets (connection monikers), FB parameters " +
                 "(discrepancy, Tof off-delays, EDM, restart). Flags [inferred] wiring.")]
    public string SafetyReadProgram(CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_read_program", null, () =>
            bridge.Dispatcher.Run(() => new SafetyCoordinator(bridge.Dispatcher.Session).ReadProgram()), cancellationToken);

    [McpServerTool(Name = "twincat_safety_add_alias_device", ReadOnly = false, Destructive = true)]
    [Description("Create a digital alias device: a BOOL between safety logic and standard PLC. " +
                 "EXPERIMENTAL: the XAE reload step is not yet verified against a live TwinSAFE project. Validates the " +
                 "name, allocates an unused SDSID, writes a standard digital .sds (Type 1, Crc 0) next to the group's alias " +
                 "devices, registers it in .splcproj (the .sds is rolled back if that fails), reads it back and reloads the " +
                 "project in the XAE. Refuses an existing name. The CRC stays 0 and is never computed: run 'Verify Complete " +
                 "Safety Project' in the TwinSAFE editor before download. Never downloads or activates the safety project.")]
    public string SafetyAddAliasDevice(
        [Description("Signal name = .sds file name: an IEC identifier with a configured prefix (default bSI_, bSQ_, SI, " +
                     "SQ; PTC_XAE_MCP_SAFETY_PREFIXES overrides).")]
        string signalName,
        [Description("2 = '1 Digital Output (Standard)': safety → standard PLC (e.g. bSI_ feedback). " +
                     "1 = '1 Digital Input (Standard)': standard PLC → safety (e.g. bSQ_ request). Default 2.")]
        int subType = 2,
        [Description("Group (.sal name without extension). Required only when the project has more than one group.")]
        string? group = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_add_alias_device",
            new { signalName, subType, group }, () =>
            bridge.Dispatcher.Run(() =>
                new SafetyCoordinator(bridge.Dispatcher.Session).AddAliasDevice(signalName, subType, group)), cancellationToken);

    [McpServerTool(Name = "twincat_safety_rename_alias_device", ReadOnly = false, Destructive = false)]
    [Description("Rename a standard alias device of the TwinCAT Safety project. " +
                 "The XAE renames the .sds item like F2 in the Solution Explorer, so the TwinSAFE editor updates the " +
                 ".splcproj and its checksum; the SDSID and the .sds content stay, the safety logic binds the device by " +
                 "SDSID. Checks first (device exists and is standard, new name free, IEC identifier with a safety prefix), " +
                 "reads the files back after. Hardware alias devices are refused. Never downloads or activates the safety project.")]
    public string SafetyRenameAliasDevice(
        [Description("Current name = .sds file name without extension, e.g. 'Standard In Var 1'. From twincat_safety_list.")]
        string oldName,
        [Description("New name: an IEC identifier with a configured prefix (default bSI_, bSQ_, SI, SQ; " +
                     "PTC_XAE_MCP_SAFETY_PREFIXES overrides).")]
        string newName,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_rename_alias_device",
            new { oldName, newName }, () =>
            bridge.Dispatcher.Run(() =>
                new SafetyCoordinator(bridge.Dispatcher.Session).RenameAliasDevice(oldName, newName)), cancellationToken);

    [McpServerTool(Name = "twincat_safety_run_commands", ReadOnly = false, Destructive = true)]
    [Description("Create function blocks and assign variables in a TwinSAFE group. Uses the editor's own command line. " +
                 "Statements end with ';'. '<type> <instance> <network>' creates a built-in block (safeAnd, safeOr, " +
                 "safeEstop, safeMon, safeOpmode, safeTwohand, safeDecouple, safeEdm, safeTon, safeTof, ...) in an existing " +
                 "network; '<fb>-><port> = <variable>' puts a variable on an input or output port (also of a user function " +
                 "block that is already placed) and creates the variable if it is new. Checked against the saved group " +
                 "first (network, free instance name, port, port still free). The editor runs the script as one " +
                 "transaction: all statements or none; a refused statement is named. Then the editor saves and every " +
                 "statement is read back from the file; a group that does not validate yet is saved all the same, " +
                 "with [Warn]. Not done: connections between blocks, block parameters, links to " +
                 "alias devices, creating networks or user function blocks. Needs the graphical editor, no other group " +
                 "editor open and no unsaved changes in the group. Never verifies, downloads or activates the safety project.")]
    public string SafetyRunCommands(
        [Description("The script, e.g. 'safeEstop FBEStop1 Network1; FBEStop1->EStopIn1 = SI_EStop_K1; " +
                     "FBEStop1->EStopOut = EStop_Ok;'. Names are IEC identifiers; types and ports are case-sensitive.")]
        string commands,
        [Description("Group (.sal name without extension). Required only when the project has more than one group.")]
        string? group = null,
        [Description("Save the group in the editor and read every statement back from the file. Default true. " +
                     "false leaves the changes unsaved in the open editor.")]
        bool save = true,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_run_commands",
            new { group, save, commands }, () =>
            bridge.Dispatcher.Run(() =>
                new SafetyCoordinator(bridge.Dispatcher.Session).RunCommands(group, commands, save)), cancellationToken);

    [McpServerTool(Name = "twincat_safety_link_variables", ReadOnly = false, Destructive = true)]
    [Description("Link TwinSAFE group variables to alias-device inputs and outputs. Uses the editor's own mapping dialog. " +
                 "One link per line: '<variable> <- <alias device> | <io>' (the device's input feeds the variable) or " +
                 "'<variable> -> <alias device> | <io>' (the variable drives the device's output); '| <io>' may be left " +
                 "out for a device with one IO (a standard alias device). Checked first: the variable exists in the saved " +
                 "group, the alias device exists (twincat_safety_list), and the variable has nothing on that side yet " +
                 "(the dialog would replace it; such a link is refused). Then, per link, the editor's Variables table and " +
                 "mapping dialog are driven in the background; the dialog must show exactly the one IO as selected before " +
                 "OK. One failed link drops all links of the call. Then the editor saves and every link is read back from " +
                 "the file (variable, side, SDSID); a group that does not validate yet is saved all the same, with [Warn]. A link takes several seconds, with many alias devices much longer; " +
                 "send about 20 per call. Needs the graphical editor, no other group editor open and no unsaved changes " +
                 "in the group. Never creates alias devices; never verifies, downloads or activates the safety project.")]
    public string SafetyLinkVariables(
        [Description("The links, e.g. 'SI_EStop_K1 <- Term 5 (EL1918) | FSIN Module 1.Input\nFromS_EStopOk -> Standard Out Var 1'. " +
                     "Alias device and IO names exactly as the editor's mapping dialog shows them.")]
        string links,
        [Description("Group (.sal name without extension). Required only when the project has more than one group.")]
        string? group = null,
        [Description("Save the group in the editor and read every link back from the file. Default true. " +
                     "false leaves the changes unsaved in the open editor.")]
        bool save = true,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_link_variables",
            new { group, save, links }, () =>
            bridge.Dispatcher.Run(() =>
                new SafetyCoordinator(bridge.Dispatcher.Session).LinkVariables(group, links, save)), cancellationToken);

    [McpServerTool(Name = "twincat_safety_link_alias_device", ReadOnly = false, Destructive = true)]
    [Description("Link an alias device's EL1918 connection-image symbol to a standard-PLC symbol. " +
                 "Needs the safety project mapped/built so the connection symbol exists; otherwise a precondition error.")]
    public string SafetyLinkAliasDevice(
        [Description("Tree path of the alias device's connection-image symbol, " +
                     "e.g. 'TISC^TwinSAFE_PLC^Alias Devices^bSI_DriveReleased'.")]
        string aliasDevicePath,
        [Description("Dot path of the standard-PLC symbol, e.g. 'GVL_Safety.bSI_DriveReleased'.")]
        string plcSymbolPath,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_safety_link_alias_device",
            new { aliasDevicePath, plcSymbolPath }, () =>
            bridge.Dispatcher.Run(() =>
                bridge.Dispatcher.Session.SafetyLinkAliasDevice(aliasDevicePath, plcSymbolPath)), cancellationToken);

    // twincat_safety_probe_create_alias moved to TwinCatMcpToolsDiagnostics
    // (Mcp/TwinCatMcpTools.Diagnostics.cs) — a write-probe research tool, registered only
    // with --diagnostics / PTC_XAE_MCP_DIAGNOSTICS=1.
}
