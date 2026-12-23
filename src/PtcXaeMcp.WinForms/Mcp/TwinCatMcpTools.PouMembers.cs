using PtcXaeMcp.WinForms.Security;
using PtcXaeMcp.WinForms.TwinCat;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace PtcXaeMcp.WinForms;

// PLCopen interchange. Members, deletion and renaming are the generic twincat_plc_* verbs
// (TwinCatMcpTools.PlcObjects.cs).
internal sealed partial class TwinCatMcpTools
{
    [McpServerTool(Name = "twincat_plcopen_export", ReadOnly = false, Destructive = true)]
    [Description("Export one or more PLC objects to a PLCopen XML file. The file keeps their folders in the PLC project. An [Error] names objects " +
                 "the XAE exported without content (such a file cannot be imported).")]
    public string PlcOpenExport(
        [Description("Absolute path of the XML file to write.")] string filePath,
        [Description("';'-separated dotted object names relative to the PLC project, e.g. \"POUs.FB_Foo;POUs.MAIN\" (a bare name without its container fails).")] string selector,
        [Description(PlcProjectNameHelp)] string? plcProjectName = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_plcopen_export",
            new { filePath, selector, plcProjectName }, () =>
            bridge.Dispatcher.Run(() =>
                McpPathGuard.CheckRequiredFile(filePath, bridge.Dispatcher.Session, "filePath")
                ?? new PouMembersCoordinator(bridge.Dispatcher.Session).PlcOpenExport(filePath, selector, plcProjectName)), cancellationToken);

    [McpServerTool(Name = "twincat_plcopen_import", ReadOnly = false, Destructive = true)]
    [Description("Import objects from a PLCopen XML file into a PLC project. Existing objects are replaced where they are; new " +
                 "ones go into the folder the file names (project root if it names none). Logs the XAE out first (refused if that fails). " +
                 "Verified against the PLC tree: an object that did not arrive or a \"<Name>_1\" copy that was not asked for is an [Error].")]
    public string PlcOpenImport(
        [Description("Absolute path of the XML file to read.")] string filePath,
        [Description("On a name conflict: None (refuse), Rename (import as <Name>_1), Replace or Skip (default, non-destructive).")] string? conflictMode = null,
        [Description(PlcProjectNameHelp)] string? plcProjectName = null,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_plcopen_import",
            new { filePath, conflictMode, plcProjectName }, () =>
            bridge.Dispatcher.Run(() =>
                McpPathGuard.CheckRequiredFile(filePath, bridge.Dispatcher.Session, "filePath")
                ?? new PouMembersCoordinator(bridge.Dispatcher.Session).PlcOpenImport(filePath, conflictMode, plcProjectName)), cancellationToken);
}
