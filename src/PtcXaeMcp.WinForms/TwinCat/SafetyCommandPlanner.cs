using System.Globalization;
using System.Text;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>What <see cref="SafetyCommandPlanner.Plan"/> found: the group file and the checked statements. Nothing is written.</summary>
internal sealed record SafetyCommandPlan(
    string SplcprojPath,
    string Group,
    string SalRelativePath,
    string SalFullPath,
    IReadOnlyList<SafetyCommand> Commands,
    DateTime SalWriteTimeUtc);   // the group file's time stamp before the editor is asked

/// <summary>
/// The disk side of running a command script in a TwinSAFE group editor: pick the group, parse and check the
/// statements against the group file before anything is sent, and compare every statement with the file after the
/// editor saved it. The editor is the only writer of the group file; this class never writes. COM-free.
/// </summary>
internal static class SafetyCommandPlanner
{
    /// <summary>Every check that needs no editor. Throws <see cref="InvalidOperationException"/> naming all problems.</summary>
    public static SafetyCommandPlan Plan(string splcprojPath, string? group, string? commands)
    {
        SafetyCommandParseResult parsed = SafetyCommandScript.Parse(commands);
        if (parsed.Errors.Count > 0)
            throw new InvalidOperationException(Listed("The command script is not valid; nothing was sent to the editor.", parsed.Errors));

        string projectDir = Path.GetFullPath(Path.GetDirectoryName(splcprojPath)
            ?? throw new InvalidOperationException($"'{splcprojPath}' has no directory."));
        SplcprojStructure structure = SafetySplcprojParser.Parse(File.ReadAllText(splcprojPath, Encoding.UTF8));
        string salRel = PickGroup(structure.Groups, group);
        string salFull = Path.GetFullPath(Path.Combine(projectDir, salRel.Replace('\\', Path.DirectorySeparatorChar)));
        if (!File.Exists(salFull))
            throw new InvalidOperationException($"The group file '{salRel}' is registered in the .splcproj but missing on disk.");

        SafetySalModel model = SafetySalModel.Parse(File.ReadAllText(salFull, Encoding.UTF8));
        IReadOnlyList<string> problems = SafetyCommandScript.Preflight(parsed.Commands, model);
        if (problems.Count > 0)
            throw new InvalidOperationException(Listed(
                $"The command script does not fit group '{NameOf(salRel)}' as saved; nothing was sent to the editor.", problems));

        return new SafetyCommandPlan(splcprojPath, NameOf(salRel), salRel, salFull, parsed.Commands, File.GetLastWriteTimeUtc(salFull));
    }

    /// <summary>
    /// Compares every statement with the group file after the editor saved it. Throws
    /// <see cref="InvalidOperationException"/> when the file was not written or a statement is not in it.
    /// </summary>
    public static void ReadBack(SafetyCommandPlan plan)
    {
        if (File.GetLastWriteTimeUtc(plan.SalFullPath) == plan.SalWriteTimeUtc)
            throw new InvalidOperationException(
                $"The editor accepted the script, but '{plan.SalRelativePath}' was not written. The changes are in the open " +
                "editor only: save with twincat_save_project (answer a validation question in the XAE) and read the group back with twincat_safety_read_program.");

        SafetySalModel saved = SafetySalModel.Parse(File.ReadAllText(plan.SalFullPath, Encoding.UTF8));
        IReadOnlyList<string> mismatches = SafetyCommandScript.Verify(plan.Commands, saved);
        if (mismatches.Count > 0)
            throw new InvalidOperationException(Listed(
                $"The editor accepted the script and saved '{plan.SalRelativePath}', but the file does not show " +
                $"{mismatches.Count.ToString(CultureInfo.InvariantCulture)} of {plan.Commands.Count.ToString(CultureInfo.InvariantCulture)} statements. Check the group in the TwinSAFE editor.",
                mismatches));
    }

    internal static string Describe(SafetyCommandPlan plan, bool saved)
    {
        int blocks = plan.Commands.Count(c => c.Kind == SafetyCommandKind.AddFunctionBlock);
        int assignments = plan.Commands.Count - blocks;
        var sb = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Group '{plan.Group}': {plan.Commands.Count.ToString(CultureInfo.InvariantCulture)} statements accepted by the TwinSAFE editor " +
                $"({blocks.ToString(CultureInfo.InvariantCulture)} function blocks created, {assignments.ToString(CultureInfo.InvariantCulture)} variables assigned).");
        if (saved)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Saved and read back from {plan.SalRelativePath}: every statement is in the file.");
        else
            sb.AppendLine("  NOT saved (save=false): the changes are in the open editor only and were not read back from the file.");
        sb.AppendLine("  Not done here: connections between function blocks, block parameters, links of variables to alias devices.")
          .AppendLine("  The project checksum is the editor's: run 'Verify Complete Safety Project' before any download. Nothing was downloaded or activated.");
        return sb.ToString();
    }

    internal static string PickGroup(IReadOnlyList<string> groups, string? group)
    {
        if (groups.Count == 0)
            throw new InvalidOperationException("The safety project has no group (.sal).");
        if (string.IsNullOrWhiteSpace(group))
        {
            if (groups.Count == 1) return groups[0];
            throw new InvalidOperationException(
                $"The safety project has {groups.Count.ToString(CultureInfo.InvariantCulture)} groups; name one with group: {string.Join(", ", groups.Select(NameOf))}.");
        }

        string wanted = group.Trim();
        var matches = groups.Where(g => string.Equals(NameOf(g), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException($"The safety project has no group '{wanted}' (groups: {string.Join(", ", groups.Select(NameOf))})."),
            _ => throw new InvalidOperationException($"'{wanted}' names {matches.Count.ToString(CultureInfo.InvariantCulture)} groups ({string.Join(", ", matches)})."),
        };
    }

    internal static string Listed(string headline, IReadOnlyList<string> items)
    {
        const int shown = 20;
        var sb = new StringBuilder(headline);
        foreach (string item in items.Take(shown)) sb.Append("\n  ").Append(item);
        if (items.Count > shown)
            sb.Append(CultureInfo.InvariantCulture, $"\n  … and {items.Count - shown} more");
        return sb.ToString();
    }

    internal static string NameOf(string salRelativePath) =>
        Path.GetFileNameWithoutExtension(salRelativePath.Replace('/', '\\').Split('\\')[^1]);
}
