using System.Globalization;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

// COM-free parts of the three safety-project tools (add an existing project, target system, physical device of a
// hardware alias device): argument checks, the readers of the files the TwinSAFE editor writes, and the match
// between a TwinCAT tree path and the editor's device-selection dialogs. Unit-tested without an XAE.
//
// The files are only READ here. TargetSystemConfig.xml, the .sds files and the .splcproj carry a checksum that
// only the TwinSAFE editor computes; every change goes through the editor (its pages and dialogs), never on disk.

/// <summary>The target system of a safety project as saved in its <c>TargetSystemConfig.xml</c>.</summary>
internal sealed record SafetyTargetSystemInfo(
    string? Type,          // <TargetSystemType>, e.g. HSafetyPLC
    string? SubType,       // <TargetSystemSubType>, e.g. EL6910: the "Target System" choice of the editor
    bool IsExternal,       // <IsExternalDevice>
    long? ObjectId,        // <TargetSystemObjectId>: the ObjectId of the linked I/O device; null when not linked
    string? ObjectName,    // <TargetSystemObjectName>: its name in the I/O tree
    string? FsoeAddress,   // <FSOEAddress>
    string? AmsNetId,      // <AmsNetID>
    string? AmsPort);      // <AmsPort>

/// <summary>A hardware (safe) alias device as saved in its <c>.sds</c> file.</summary>
internal sealed record SafetyHardwareAliasInfo(
    int? Type,             // <AliasDeviceType><Type>
    int? SubType,          // <AliasDeviceType><SubType>
    long? ObjectId,        // <SafetyAliasDevice><ObjectId>: the ObjectId of the linked I/O item; null or 0 = not linked
    string? LinkingMode,   // <SafetyAliasDevice><LinkingMode>
    string? SafeAddress,   // <SafetyAliasDevice><SafeAddress>
    string? ConnectionType);

/// <summary>One node of a device-selection dialog: its path from the dialog's root, root first.</summary>
internal sealed record SafetyDialogNode(IReadOnlyList<string> Path)
{
    public string Text => string.Join(" > ", Path);
}

internal static class SafetyProjectSetup
{
    public const string TargetSystemConfigFile = "TargetSystemConfig.xml";

    // ---- add existing ------------------------------------------------------------------------------------

    /// <summary>
    /// Null when <paramref name="path"/> is an absolute path of an existing <c>.splcproj</c>, else the reason.
    /// Only the .splcproj source is offered: the .tfzip and .xml sources the Automation Interface also accepts
    /// were not verified live.
    /// </summary>
    public static string? CheckExistingProjectPath(string? path) =>
        PlcProjectLifecycleArgs.RequireExistingFile(path, "path", ".splcproj");

    /// <summary>The name the XAE gives a project taken in from <paramref name="splcprojPath"/>: the file name.</summary>
    public static string ProjectNameOf(string splcprojPath) => Path.GetFileNameWithoutExtension(splcprojPath);

    /// <summary>
    /// Null when no safety project of the solution already uses <paramref name="name"/> (case-insensitive) or
    /// <paramref name="splcprojPath"/>; else the reason (the XAE would answer with a modal dialog).
    /// </summary>
    public static string? CheckNotInSolution(string name, string splcprojPath, IEnumerable<(string Name, string? ProjectPath)> existing)
    {
        foreach (var (n, p) in existing)
        {
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                return $"A safety project named '{n}' is already in the solution. Nothing was changed.";
            if (p is not null && SamePath(p, splcprojPath))
                return $"'{splcprojPath}' is already in the solution as safety project '{n}'. Nothing was changed.";
        }
        return null;
    }

    // ---- target system -----------------------------------------------------------------------------------

    /// <summary>Reads <c>TargetSystemConfig.xml</c>. Throws <see cref="InvalidOperationException"/> when it cannot be read.</summary>
    public static SafetyTargetSystemInfo ReadTargetSystem(string path)
    {
        XElement root = LoadRoot(path, "TargetSystemConfig");
        string? Text(string name) => Clean(root.Element(name)?.Value);
        return new SafetyTargetSystemInfo(
            Type: Text("TargetSystemType"),
            SubType: Text("TargetSystemSubType"),
            IsExternal: string.Equals(Text("IsExternalDevice"), "true", StringComparison.OrdinalIgnoreCase),
            ObjectId: ParseLong(Text("TargetSystemObjectId")),
            ObjectName: Text("TargetSystemObjectName"),
            FsoeAddress: Text("FSOEAddress"),
            AmsNetId: Text("AmsNetID"),
            AmsPort: Text("AmsPort"));
    }

    /// <summary>
    /// Null when <paramref name="targetType"/> looks like a target-system name of the editor's list (letters,
    /// digits, '-'), else the reason. The list itself is checked in the editor.
    /// </summary>
    public static string? CheckTargetType(string? targetType)
    {
        if (targetType is null) return null;
        string t = targetType.Trim();
        if (t.Length == 0) return "targetType must not be blank (omit it to keep the current target system).";
        if (t.Length > 32 || !t.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return $"targetType '{targetType}' is not a target-system name such as EL6910 or EL1918.";
        return null;
    }

    // ---- hardware alias device ---------------------------------------------------------------------------

    /// <summary>
    /// Reads a hardware alias device (.sds with a <c>SafetyAliasDevice</c> element). Throws
    /// <see cref="InvalidOperationException"/> for a standard alias device or an unreadable file.
    /// </summary>
    public static SafetyHardwareAliasInfo ReadHardwareAlias(string path)
    {
        XElement root = LoadRoot(path, "SafetyDeviceDesc");
        XElement? safe = root.Element("SafetyAliasDevice");
        if (safe is null)
        {
            string kind = root.Element("StandardAliasDevice") is not null ? "a standard alias device (standard PLC ↔ safety logic)" : "no hardware alias device";
            throw new InvalidOperationException($"'{Path.GetFileNameWithoutExtension(path)}' is {kind}; it has no physical I/O device to link.");
        }
        XElement? type = root.Element("AliasDeviceType");
        return new SafetyHardwareAliasInfo(
            Type: ParseInt(type?.Element("Type")?.Value),
            SubType: ParseInt(type?.Element("SubType")?.Value),
            ObjectId: ParseLong(Clean(safe.Element("ObjectId")?.Value)),
            LinkingMode: Clean(safe.Element("LinkingMode")?.Value),
            SafeAddress: Clean(safe.Element("SafeAddress")?.Value),
            ConnectionType: Clean(safe.Element("ConnectionType")?.Value));
    }

    // ---- tree paths ----------------------------------------------------------------------------------------

    /// <summary>
    /// Splits an I/O tree path such as <c>TIID^Device 1 (EtherCAT)^Term 1 (EK1100)^Term 2 (EL6910)</c> into
    /// its segments. Null (with <paramref name="error"/>) unless it starts with <c>TIID</c> and names at least
    /// a device and one item below it.
    /// </summary>
    public static IReadOnlyList<string>? SplitIoPath(string? path, string paramName, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path)) { error = $"{paramName} is required."; return null; }
        string[] parts = path.Split('^').Select(p => p.Trim()).ToArray();
        if (!string.Equals(parts[0], "TIID", StringComparison.OrdinalIgnoreCase) || parts.Length < 3 || parts.Any(p => p.Length == 0))
        {
            error = $"{paramName} '{path}' is not an I/O tree path such as 'TIID^Device 1 (EtherCAT)^Term 1 (EK1100)^Term 2 (EL6910)' " +
                    "(twincat_get_fieldbus_topology lists them).";
            return null;
        }
        return parts;
    }

    /// <summary>
    /// The node of a device-selection dialog that shows the I/O item <paramref name="ioPath"/> (TIID segments).
    /// The dialogs show the I/O tree under two root levels of their own (named in the XAE's language, e.g.
    /// "I/O" &gt; "Devices") and may leave out levels in between (the alias-device dialog lists the terminals
    /// of a device without their couplers). So a node matches when its path below the two root levels starts
    /// with the device, ends with the item and keeps the order of the I/O path. Exactly one node must match.
    /// </summary>
    public static SafetyDialogNode? MatchDialogNode(IReadOnlyList<SafetyDialogNode> nodes, IReadOnlyList<string> ioPath, out string? error)
    {
        error = null;
        var wanted = ioPath.Skip(1).ToList();   // without TIID
        var hits = nodes.Where(n => n.Path.Count >= 3 && IsOrderedSubsequence(n.Path.Skip(2).ToList(), wanted)).ToList();
        if (hits.Count == 1) return hits[0];

        string leaves = string.Join(", ", nodes.Where(n => n.Path.Count >= 4).Select(n => "'" + string.Join(" > ", n.Path.Skip(2)) + "'"));
        error = hits.Count == 0
            ? $"The editor's dialog does not offer '{string.Join("^", ioPath)}'. It offers: {(leaves.Length == 0 ? "nothing" : leaves)}."
            : $"The editor's dialog shows '{string.Join("^", ioPath)}' {hits.Count.ToString(CultureInfo.InvariantCulture)} times " +
              $"({string.Join(", ", hits.Select(h => "'" + h.Text + "'"))}); rename the I/O items so that the path is unique.";
        return null;
    }

    // shown: device first, item last, in the order of wanted; wanted may have more levels in between.
    private static bool IsOrderedSubsequence(IReadOnlyList<string> shown, IReadOnlyList<string> wanted)
    {
        if (shown.Count == 0 || shown.Count > wanted.Count) return false;
        if (!Same(shown[0], wanted[0]) || !Same(shown[^1], wanted[^1])) return false;
        int w = 0;
        foreach (string s in shown)
        {
            while (w < wanted.Count && !Same(s, wanted[w])) w++;
            if (w == wanted.Count) return false;
            w++;
        }
        return true;
    }

    /// <summary>Parses an ObjectId as the system manager writes it (<c>#x03020002</c>) or as a decimal number.</summary>
    public static long? ParseObjectId(string? text)
    {
        string? t = Clean(text);
        if (t is null) return null;
        if (t.StartsWith("#x", StringComparison.OrdinalIgnoreCase) || t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex) ? hex : null;
        return ParseLong(t);
    }

    public static string FormatObjectId(long id) => "#x" + id.ToString("X8", CultureInfo.InvariantCulture);

    // ---- helpers -------------------------------------------------------------------------------------------

    private static XElement LoadRoot(string path, string expected)
    {
        XDocument doc;
        try { doc = XDocument.Load(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            throw new InvalidOperationException($"'{path}' cannot be read: {ex.Message}", ex);
        }
        XElement root = doc.Root ?? throw new InvalidOperationException($"'{path}' is empty.");
        if (root.Name.LocalName != expected)
            throw new InvalidOperationException($"'{path}' is no {expected} file (root element <{root.Name.LocalName}>).");
        return root;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static long? ParseLong(string? s) =>
        long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : null;

    private static int? ParseInt(string? s) =>
        int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.Ordinal);

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
