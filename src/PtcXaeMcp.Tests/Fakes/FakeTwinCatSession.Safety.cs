using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests.Fakes;

internal sealed partial class FakeTwinCatSession
{
    public string SafetyReconDump { get; set; } = "(fake)";
    public string SafetyRecon()
    {
        CallLog.Add("SafetyRecon()");
        return SafetyReconDump;
    }

    public string SafetyProbeDump { get; set; } = "(fake probe)";
    public Exception? SafetyProbeThrows { get; set; }
    public string SafetyProbeCreateAliasDevice(string? targetPath, string? aliasName, string? subTypesCsv, bool attemptWrite)
    {
        CallLog.Add($"SafetyProbeCreateAliasDevice(target={targetPath ?? "<null>"},name={aliasName ?? "<null>"},subTypes={subTypesCsv ?? "<null>"},attemptWrite={attemptWrite})");
        if (SafetyProbeThrows is not null) throw SafetyProbeThrows;
        return SafetyProbeDump;
    }

    // ── production safety tools ───────────────────────────────────────────────
    public string SafetyListDump { get; set; } = "(fake list)";
    public Exception? SafetyListThrows { get; set; }
    public string SafetyList()
    {
        CallLog.Add("SafetyList()");
        if (SafetyListThrows is not null) throw SafetyListThrows;
        return SafetyListDump;
    }

    public string SafetyReadIoMapDump { get; set; } = "(fake io-map)";
    public Exception? SafetyReadIoMapThrows { get; set; }
    public string SafetyReadIoMap()
    {
        CallLog.Add("SafetyReadIoMap()");
        if (SafetyReadIoMapThrows is not null) throw SafetyReadIoMapThrows;
        return SafetyReadIoMapDump;
    }

    public string SafetyReadProgramDump { get; set; } = "(fake program)";
    public Exception? SafetyReadProgramThrows { get; set; }
    public string SafetyReadProgram()
    {
        CallLog.Add("SafetyReadProgram()");
        if (SafetyReadProgramThrows is not null) throw SafetyReadProgramThrows;
        return SafetyReadProgramDump;
    }

    public string SafetyAddAliasDeviceResult { get; set; } = "(fake add)";
    public Exception? SafetyAddAliasDeviceThrows { get; set; }
    public string SafetyAddAliasDevice(string signalName, int subType, string? group)
    {
        CallLog.Add($"SafetyAddAliasDevice(signal={signalName},subType={subType},group={group ?? "<null>"})");
        if (SafetyAddAliasDeviceThrows is not null) throw SafetyAddAliasDeviceThrows;
        return SafetyAddAliasDeviceResult;
    }

    public string SafetyAddAliasDevice(string signalName, int subType)
    {
        CallLog.Add($"SafetyAddAliasDevice(signal={signalName},subType={subType})");
        if (SafetyAddAliasDeviceThrows is not null) throw SafetyAddAliasDeviceThrows;
        return SafetyAddAliasDeviceResult;
    }

    public string SafetyRenameAliasDeviceResult { get; set; } = "(fake rename)";
    public Exception? SafetyRenameAliasDeviceThrows { get; set; }
    public string SafetyRenameAliasDevice(string oldName, string newName)
    {
        CallLog.Add($"SafetyRenameAliasDevice(old={oldName},new={newName})");
        if (SafetyRenameAliasDeviceThrows is not null) throw SafetyRenameAliasDeviceThrows;
        return SafetyRenameAliasDeviceResult;
    }

    public string SafetyRunCommandsResult { get; set; } = "(fake run commands)";
    public Exception? SafetyRunCommandsThrows { get; set; }
    public string SafetyRunCommands(string? group, string commands, bool save)
    {
        CallLog.Add($"SafetyRunCommands(group={group},save={save},commands={commands})");
        if (SafetyRunCommandsThrows is not null) throw SafetyRunCommandsThrows;
        return SafetyRunCommandsResult;
    }

    public string SafetyLinkVariablesResult { get; set; } = "(fake link variables)";
    public Exception? SafetyLinkVariablesThrows { get; set; }
    public string SafetyLinkVariables(string? group, string links, bool save)
    {
        CallLog.Add($"SafetyLinkVariables(group={group},save={save},links={links})");
        if (SafetyLinkVariablesThrows is not null) throw SafetyLinkVariablesThrows;
        return SafetyLinkVariablesResult;
    }

    public string SafetyLinkAliasDeviceResult { get; set; } = "(fake link)";
    public Exception? SafetyLinkAliasDeviceThrows { get; set; }
    public string SafetyLinkAliasDevice(string aliasDevicePath, string plcSymbolPath)
    {
        CallLog.Add($"SafetyLinkAliasDevice(alias={aliasDevicePath},plc={plcSymbolPath})");
        if (SafetyLinkAliasDeviceThrows is not null) throw SafetyLinkAliasDeviceThrows;
        return SafetyLinkAliasDeviceResult;
    }

    public string SafetyProjectAddExistingResult { get; set; } = "(fake add safety project)";
    public Exception? SafetyProjectAddExistingThrows { get; set; }
    public string SafetyProjectAddExisting(string splcprojPath, PlcProjectAddMode mode)
    {
        CallLog.Add($"SafetyProjectAddExisting(path={splcprojPath},mode={mode})");
        if (SafetyProjectAddExistingThrows is not null) throw SafetyProjectAddExistingThrows;
        return SafetyProjectAddExistingResult;
    }

    public string SafetyTargetSystemResult { get; set; } = "(fake target system)";
    public Exception? SafetyTargetSystemThrows { get; set; }
    public string SafetyTargetSystem(string? project, string? targetType, string? ioDevicePath, bool? deletePreviousProcessImage)
    {
        CallLog.Add($"SafetyTargetSystem(project={project},type={targetType},io={ioDevicePath},deletePrevious={deletePreviousProcessImage})");
        if (SafetyTargetSystemThrows is not null) throw SafetyTargetSystemThrows;
        return SafetyTargetSystemResult;
    }

    public string SafetyAliasDevicePhysicalResult { get; set; } = "(fake alias physical)";
    public Exception? SafetyAliasDevicePhysicalThrows { get; set; }
    public string SafetyAliasDevicePhysical(string? project, string aliasDevice, string? ioPath)
    {
        CallLog.Add($"SafetyAliasDevicePhysical(project={project},alias={aliasDevice},io={ioPath})");
        if (SafetyAliasDevicePhysicalThrows is not null) throw SafetyAliasDevicePhysicalThrows;
        return SafetyAliasDevicePhysicalResult;
    }
}
