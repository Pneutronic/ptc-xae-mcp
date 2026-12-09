using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>What <see cref="SafetyAliasDeviceRenamer.Plan"/> found: the device and where it will go. Nothing is written.</summary>
internal sealed record SafetyAliasRenamePlan(
    string SplcprojPath,
    string OldName,
    string NewName,
    string OldRelativePath,
    string NewRelativePath,
    string OldFullPath,
    string NewFullPath,
    int SdsId,
    int? SubType,
    string? ProjectCrc,                       // <Project Crc="…"> of the .splcproj before the rename; null when absent
    IReadOnlyList<string> SafetyVariables);   // "<group>: <variable>" of the .sal usages bound to this SDSID

/// <summary>What the .splcproj and the .sds say after the XAE renamed the item.</summary>
internal sealed record SafetyAliasRenameResult(SafetyAliasRenamePlan Plan, int SdsIdReadBack, int? SubTypeReadBack, string? ProjectCrcAfter);

/// <summary>
/// The disk side of renaming a standard alias device of a TwinCAT Safety project. The device name IS the <c>.sds</c>
/// file name (the file content carries no name) and the safety logic (<c>.sal</c>) binds the device by SDSID. The
/// rename itself is done by the XAE (<c>ProjectItem.Name</c>), because the TwinSAFE editor then rewrites the
/// <c>.splcproj</c> entry AND its project checksum (<c>&lt;Project Crc&gt;</c>); a rename on disk alone leaves that
/// checksum stale and the project in error. This class only checks beforehand and reads back afterwards. COM-free.
/// </summary>
internal static class SafetyAliasDeviceRenamer
{
    /// <summary>Every check of a rename, without writing. Throws <see cref="InvalidOperationException"/> with the reason.</summary>
    public static SafetyAliasRenamePlan Plan(string splcprojPath, string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(oldName))
            throw new InvalidOperationException("oldName is required.");
        if (SafetyAliasRules.ValidateName(newName, "newName") is { } invalid)
            throw new InvalidOperationException(invalid.StartsWith("[Error] ", StringComparison.Ordinal) ? invalid[8..] : invalid);
        if (string.Equals(oldName, newName, StringComparison.Ordinal))
            throw new InvalidOperationException($"newName equals oldName '{oldName}'; there is nothing to rename.");

        string projectDir = Path.GetFullPath(Path.GetDirectoryName(splcprojPath)
            ?? throw new InvalidOperationException($"'{splcprojPath}' has no directory."));
        var snap = SafetyProjectSnapshot.Load(splcprojPath);

        // ---- the device: exact name first, else a unique case-insensitive match ----------------
        var matches = snap.AliasDevices.Where(a => string.Equals(NameOf(a.IncludePath), oldName, StringComparison.Ordinal)).ToList();
        if (matches.Count == 0)
            matches = snap.AliasDevices.Where(a => string.Equals(NameOf(a.IncludePath), oldName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            var standard = snap.AliasDevices.Where(a => a.Info?.Type == SafetySdsAuthor.StandardAliasDeviceType)
                .Select(a => NameOf(a.IncludePath)).ToList();
            string list = standard.Count == 0
                ? "the project has no standard alias device"
                : "standard alias devices: " + string.Join(", ", standard.Take(12)) +
                  (standard.Count > 12 ? $", … ({standard.Count.ToString(CultureInfo.InvariantCulture)} in all)" : string.Empty);
            throw new InvalidOperationException($"Alias device '{oldName}' not found in the safety project ({list}).");
        }
        if (matches.Count > 1)
            throw new InvalidOperationException(
                $"'{oldName}' names {matches.Count.ToString(CultureInfo.InvariantCulture)} alias devices " +
                $"({string.Join(", ", matches.Select(m => m.IncludePath))}); rename them in the TwinSAFE editor.");

        var device = matches[0];
        if (device.Info is not { } info)
            throw new InvalidOperationException($"'{device.IncludePath}' cannot be read ({device.Problem ?? "missing"}).");
        if (info.Type != SafetySdsAuthor.StandardAliasDeviceType)
            throw new InvalidOperationException(
                $"'{NameOf(device.IncludePath)}' is not a standard alias device (AliasDeviceType Type " +
                $"{info.Type?.ToString(CultureInfo.InvariantCulture) ?? "?"}); only standard alias devices (Type 1) are " +
                "renamed — rename a hardware alias device in the TwinSAFE editor.");
        if (info.SdsId is not int sdsId)
            throw new InvalidOperationException($"'{device.IncludePath}' has no SDSID; check it in the TwinSAFE editor.");

        // ---- the new name: free in the whole project, same folder --------------------------------
        var clash = snap.AliasDevices.FirstOrDefault(a => !ReferenceEquals(a, device)
            && string.Equals(NameOf(a.IncludePath), newName, StringComparison.OrdinalIgnoreCase));
        if (clash is not null)
            throw new InvalidOperationException($"Alias device '{newName}' already exists ({clash.IncludePath}).");

        string oldRel = device.IncludePath;
        string folder = Path.GetDirectoryName(oldRel.Replace('/', '\\')) ?? string.Empty;
        string newRel = folder.Length == 0 ? newName + ".sds" : folder + "\\" + newName + ".sds";

        string oldFull = Path.GetFullPath(Path.Combine(projectDir, oldRel.Replace('\\', Path.DirectorySeparatorChar)));
        string newFull = Path.GetFullPath(Path.Combine(projectDir, newRel.Replace('\\', Path.DirectorySeparatorChar)));
        if (!newFull.StartsWith(projectDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to rename outside the safety project folder: {newFull}");
        bool caseOnly = string.Equals(oldFull, newFull, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && File.Exists(newFull))
            throw new InvalidOperationException(
                $"'{newRel}' already exists on disk but is not registered in the .splcproj; resolve it in the TwinSAFE editor first.");

        var variables = snap.IoUsage
            .Where(u => u.Usage.SdsId == sdsId && !string.IsNullOrEmpty(u.Usage.Variable))
            .Select(u => $"{u.Group}: {u.Usage.Variable}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new SafetyAliasRenamePlan(splcprojPath, NameOf(device.IncludePath), newName, oldRel, newRel, oldFull, newFull,
            sdsId, info.SubType, ProjectCrc(splcprojPath), variables);
    }

    /// <summary>
    /// Reads the project back after the XAE renamed the item: the new entry is registered with the same SDSID, the old
    /// one is gone. Throws <see cref="InvalidOperationException"/> when it does not match.
    /// </summary>
    public static SafetyAliasRenameResult ReadBack(SafetyAliasRenamePlan plan)
    {
        var after = SafetyProjectSnapshot.Load(plan.SplcprojPath);
        var landed = after.AliasDevices.FirstOrDefault(a =>
            string.Equals(Normalize(a.IncludePath), Normalize(plan.NewRelativePath), StringComparison.Ordinal));
        bool caseOnly = string.Equals(plan.OldRelativePath, plan.NewRelativePath, StringComparison.OrdinalIgnoreCase);
        bool oldGone = caseOnly || !after.AliasDevices.Any(a =>
            string.Equals(Normalize(a.IncludePath), Normalize(plan.OldRelativePath), StringComparison.OrdinalIgnoreCase));
        if (landed?.Info is not { } info || info.SdsId != plan.SdsId || !oldGone)
            throw new InvalidOperationException(
                $"The XAE accepted the rename of '{plan.OldName}', but the files on disk do not show it " +
                $"(new entry registered={landed is not null}, SDSID={landed?.Info?.SdsId?.ToString(CultureInfo.InvariantCulture) ?? "-"}, " +
                $"old entry gone={oldGone}). Save the project with twincat_save_project and check it in the TwinSAFE editor.");
        return new SafetyAliasRenameResult(plan, plan.SdsId, info.SubType, ProjectCrc(plan.SplcprojPath));
    }

    /// <summary>The <c>Crc</c> attribute of the .splcproj root element, or null.</summary>
    internal static string? ProjectCrc(string splcprojPath)
    {
        try
        {
            string head = File.ReadAllText(splcprojPath);
            var m = Regex.Match(head, @"<Project\b[^>]*\bCrc=""(\d+)""", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string Describe(SafetyAliasRenameResult r)
    {
        var p = r.Plan;
        string crc = (p.ProjectCrc, r.ProjectCrcAfter) switch
        {
            (null, null) => "the .splcproj carries no project checksum",
            (var a, var b) when a == b => $"project checksum unchanged ({b}) — run 'Verify Complete Safety Project' if the editor flags the project",
            (var a, var b) => $"project checksum updated by the TwinSAFE editor ({a ?? "-"} -> {b ?? "-"})",
        };
        var sb = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Alias device '{p.OldName}' renamed to '{p.NewName}' in the XAE.")
            .AppendLine(CultureInfo.InvariantCulture, $"  .sds: {p.OldRelativePath} -> {p.NewRelativePath}")
            .AppendLine(CultureInfo.InvariantCulture, $"  SDSID: {r.SdsIdReadBack.ToString(CultureInfo.InvariantCulture)} (unchanged; the safety logic binds the device by it)")
            .AppendLine(CultureInfo.InvariantCulture, $"  SubType: {(r.SubTypeReadBack is int st ? $"{st.ToString(CultureInfo.InvariantCulture)} = {SafetySdsAuthor.DescribeSubType(st)}" : "?")}")
            .AppendLine(CultureInfo.InvariantCulture, $"  .splcproj: entry read back; {crc}");
        if (p.SafetyVariables.Count > 0)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  Safety variables bound to it (names unchanged): {string.Join(", ", p.SafetyVariables)}");
        sb.AppendLine("  Nothing was downloaded or activated; verify the safety project before any download.");
        return sb.ToString();
    }

    private static string NameOf(string includePath) => Path.GetFileNameWithoutExtension(includePath.Replace('/', '\\').Split('\\')[^1]);

    private static string Normalize(string includePath) => includePath.Trim().Replace('/', '\\');
}
