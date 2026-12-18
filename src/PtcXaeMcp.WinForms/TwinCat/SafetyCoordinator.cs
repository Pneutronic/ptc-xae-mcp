namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Validation + error mapping for the production safety tools (issue #153, D-8). Every write is
/// validated here BEFORE the session is touched (signal-name convention, IEC identifier = safe file
/// name, supported sub type), and every exception becomes an <c>[Error] …</c> result — a failed or
/// rolled-back write never reads like success.
/// </summary>
internal sealed class SafetyCoordinator(ITwinCatSession session)
{
    private const string NoProjectPrefix = "No TwinCAT Safety project";

    public string List() => Read(session.SafetyList);

    public string ReadIoMap() => Read(session.SafetyReadIoMap);

    public string ReadProgram() => Read(session.SafetyReadProgram);

    public string AddAliasDevice(string? signalName, int subType, string? group)
    {
        if (SafetyAliasRules.Validate(signalName, subType) is { } invalid)
            return invalid;
        if (group is not null && string.IsNullOrWhiteSpace(group))
            return "[Error] group must not be blank (omit it when the project has a single group).";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        try
        {
            string result = session.SafetyAddAliasDevice(signalName!, subType, group?.Trim());
            return result.StartsWith(NoProjectPrefix, StringComparison.Ordinal)
                ? McpErrors.EnsureError(result)
                : result;
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }

    // oldName is matched against the existing devices (the TwinSAFE defaults are "Standard In Var 1" …, not IEC
    // identifiers), so it only has to be non-blank; newName follows the same rules as a created device.
    public string RenameAliasDevice(string? oldName, string? newName)
    {
        if (string.IsNullOrWhiteSpace(oldName))
            return "[Error] oldName is required.";
        if (SafetyAliasRules.ValidateName(newName, "newName") is { } invalid)
            return invalid;
        if (string.Equals(oldName, newName, StringComparison.Ordinal))
            return $"[Error] newName equals oldName '{oldName}'; there is nothing to rename.";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        try
        {
            string result = session.SafetyRenameAliasDevice(oldName, newName!);
            return result.StartsWith(NoProjectPrefix, StringComparison.Ordinal)
                ? McpErrors.EnsureError(result)
                : result;
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }

    // The script is parsed here first, so a text that is no script never reaches the XAE; the checks against the
    // group file (networks, instance names, ports) follow in the session, which knows where the project is.
    public string RunCommands(string? group, string? commands, bool save)
    {
        SafetyCommandParseResult parsed = SafetyCommandScript.Parse(commands);
        if (parsed.Errors.Count > 0)
            return "[Error] The command script is not valid; nothing was sent to the editor.\n  " + string.Join("\n  ", parsed.Errors);
        if (group is not null && string.IsNullOrWhiteSpace(group))
            return "[Error] group must not be blank (omit it when the project has a single group).";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        try
        {
            string result = session.SafetyRunCommands(group?.Trim(), commands!, save);
            return result.StartsWith(NoProjectPrefix, StringComparison.Ordinal)
                ? McpErrors.EnsureError(result)
                : result;
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }

    public string LinkVariables(string? group, string? links, bool save)
    {
        SafetyVariableLinkParseResult parsed = SafetyVariableLinkPlanner.Parse(links);
        if (parsed.Errors.Count > 0)
            return "[Error] The links are not valid; nothing was changed.\n  " + string.Join("\n  ", parsed.Errors);
        if (group is not null && string.IsNullOrWhiteSpace(group))
            return "[Error] group must not be blank (omit it when the project has a single group).";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        try
        {
            string result = session.SafetyLinkVariables(group?.Trim(), links!, save);
            return result.StartsWith(NoProjectPrefix, StringComparison.Ordinal)
                ? McpErrors.EnsureError(result)
                : result;
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }

    // ---- safety projects (issue #140) --------------------------------------------------------------------------

    public string AddExistingProject(string? path, string? mode)
    {
        string? modeError = PlcProjectLifecycleArgs.ParseMode(mode, out var parsed);
        string? invalid = SafetyProjectSetup.CheckExistingProjectPath(path) ?? modeError;
        if (invalid is not null) return "[Error] " + invalid;
        return Write(() => session.SafetyProjectAddExisting(Path.GetFullPath(path!), parsed));
    }

    public string TargetSystem(string? project, string? targetType, string? ioDevice, string? previousProcessImage = null)
    {
        bool? deletePrevious;
        switch (previousProcessImage?.Trim().ToUpperInvariant())
        {
            case null: deletePrevious = null; break;
            case "KEEP": deletePrevious = false; break;
            case "DELETE": deletePrevious = true; break;
            default: return $"[Error] previousProcessImage '{previousProcessImage}' is not KEEP or DELETE.";
        }
        if (BlankProject(project) is { } blank) return blank;
        if (SafetyProjectSetup.CheckTargetType(targetType) is { } badType) return "[Error] " + badType;
        if (ioDevice is not null && SafetyProjectSetup.SplitIoPath(ioDevice, "ioDevice", out string? badPath) is null)
            return "[Error] " + badPath;
        return Write(() => session.SafetyTargetSystem(project?.Trim(), targetType?.Trim(), ioDevice?.Trim(), deletePrevious));
    }

    public string AliasDevicePhysical(string? project, string? aliasDevice, string? ioDevice)
    {
        if (BlankProject(project) is { } blank) return blank;
        if (string.IsNullOrWhiteSpace(aliasDevice)) return "[Error] aliasDevice is required (twincat_safety_list lists the alias devices).";
        if (ioDevice is not null && SafetyProjectSetup.SplitIoPath(ioDevice, "ioDevice", out string? badPath) is null)
            return "[Error] " + badPath;
        return Write(() => session.SafetyAliasDevicePhysical(project?.Trim(), aliasDevice.Trim(), ioDevice?.Trim()));
    }

    private static string? BlankProject(string? project) =>
        project is not null && string.IsNullOrWhiteSpace(project)
            ? "[Error] project must not be blank (omit it when the solution has a single safety project)."
            : null;

    private string Write(Func<string> write)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        try
        {
            string result = write();
            return result.StartsWith(NoProjectPrefix, StringComparison.Ordinal) ? McpErrors.EnsureError(result) : result;
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }

    private string Read(Func<string> read)
    {
        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;
        try { return read(); }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.IsBusy(ex) ? ComCall.Describe(ex) : ex.Message);
        }
    }
}
