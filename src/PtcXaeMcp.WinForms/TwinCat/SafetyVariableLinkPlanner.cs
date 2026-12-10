using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// One link between a variable of a group and an IO of an alias device. <paramref name="FromDevice"/>: the device's
/// input feeds the variable (the variable's source, <c>&lt;-</c>); otherwise the variable drives the device's output
/// (one of the variable's targets, <c>-&gt;</c>). <paramref name="Io"/> is null when the device has a single IO.
/// </summary>
internal sealed record SafetyVariableLink(int Number, string Text, string Variable, bool FromDevice, string Device, string? Io, int SdsId = 0)
{
    public string Side => FromDevice ? "source" : "target";
}

internal sealed record SafetyVariableLinkParseResult(IReadOnlyList<SafetyVariableLink> Links, IReadOnlyList<string> Errors);

/// <summary>What <see cref="SafetyVariableLinkPlanner.Plan"/> found: the group file and the checked links. Nothing is written.</summary>
internal sealed record SafetyVariableLinkPlan(
    string SplcprojPath,
    string Group,
    string SalRelativePath,
    string SalFullPath,
    IReadOnlyList<SafetyVariableLink> Links,
    DateTime SalWriteTimeUtc);

/// <summary>
/// The disk side of linking variables of a TwinSAFE group to alias-device IOs: parse the links, check them against
/// the group file and the alias devices before the editor is asked, and read the links back from the group file
/// after the editor saved it (an <c>aliasDeviceIoUsage</c> of the variable with the device's SDSID). The editor is
/// the only writer of the group file. COM-free.
/// </summary>
internal static class SafetyVariableLinkPlanner
{
    public const int MaxLinks = 200;

    /// <summary>
    /// One link per line or per <c>;</c>: <c>&lt;variable&gt; &lt;- &lt;alias device&gt; | &lt;io&gt;</c> (input) or
    /// <c>&lt;variable&gt; -&gt; &lt;alias device&gt; | &lt;io&gt;</c> (output). <c>| &lt;io&gt;</c> may be left out for a
    /// device with one IO. Never throws.
    /// </summary>
    public static SafetyVariableLinkParseResult Parse(string? text)
    {
        var links = new List<SafetyVariableLink>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add("links is empty.");
            return new SafetyVariableLinkParseResult(links, errors);
        }

        int number = 0;
        foreach (string raw in text.Split(';', '\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            number++;
            if (number > MaxLinks)
            {
                errors.Add(string.Create(CultureInfo.InvariantCulture, $"more than {MaxLinks} links; send them in several calls."));
                break;
            }

            int input = line.IndexOf("<-", StringComparison.Ordinal);
            int output = line.IndexOf("->", StringComparison.Ordinal);
            bool fromDevice = input >= 0 && (output < 0 || input < output);
            int arrow = fromDevice ? input : output;
            if (arrow <= 0)
            {
                errors.Add(Problem(number, line, "expected '<variable> <- <alias device> | <io>' (input) or '<variable> -> <alias device> | <io>' (output)"));
                continue;
            }

            string variable = line[..arrow].Trim();
            string rest = line[(arrow + 2)..].Trim();
            int bar = rest.IndexOf('|', StringComparison.Ordinal);
            string device = (bar < 0 ? rest : rest[..bar]).Trim();
            string? io = bar < 0 ? null : rest[(bar + 1)..].Trim();
            if (!IsIdentifier(variable))
                errors.Add(Problem(number, line, $"'{variable}' is not a variable name"));
            else if (device.Length == 0)
                errors.Add(Problem(number, line, "the alias device name is missing"));
            else if (io is { Length: 0 })
                errors.Add(Problem(number, line, "the IO name after '|' is missing"));
            else
                links.Add(new SafetyVariableLink(number, line, variable, fromDevice, device, io));
        }

        if (links.Count == 0 && errors.Count == 0) errors.Add("links holds no link.");
        return new SafetyVariableLinkParseResult(links, errors);
    }

    /// <summary>Every check that needs no editor. Throws <see cref="InvalidOperationException"/> naming all problems.</summary>
    public static SafetyVariableLinkPlan Plan(string splcprojPath, string? group, string? links)
    {
        SafetyVariableLinkParseResult parsed = Parse(links);
        if (parsed.Errors.Count > 0)
            throw new InvalidOperationException(SafetyCommandPlanner.Listed("The links are not valid; nothing was changed.", parsed.Errors));

        var snapshot = SafetyProjectSnapshot.Load(splcprojPath);
        string salRel = SafetyCommandPlanner.PickGroup(snapshot.Structure.Groups, group);
        string groupName = SafetyCommandPlanner.NameOf(salRel);
        string salFull = Path.GetFullPath(Path.Combine(Path.GetFullPath(snapshot.Directory), salRel.Replace('\\', Path.DirectorySeparatorChar)));
        if (!File.Exists(salFull))
            throw new InvalidOperationException($"The group file '{salRel}' is registered in the .splcproj but missing on disk.");

        IReadOnlyDictionary<string, (int Source, int Target)> usage = VariableUsageCounts(File.ReadAllText(salFull, Encoding.UTF8));
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new List<SafetyVariableLink>();
        foreach (SafetyVariableLink link in parsed.Links)
        {
            if (!usage.TryGetValue(link.Variable, out var counts))
            {
                problems.Add(Problem(link, $"group '{groupName}' has no variable '{link.Variable}' (as saved)"));
                continue;
            }
            if (!seen.Add(link.Variable + "|" + link.Side))
            {
                problems.Add(Problem(link, $"the links already set the {link.Side} of '{link.Variable}'"));
                continue;
            }

            // The editor's dialog replaces what the variable has on that side; this tool only fills an empty side.
            int taken = link.FromDevice ? counts.Source : counts.Target;
            if (taken > 0)
            {
                problems.Add(Problem(link, link.FromDevice
                    ? $"'{link.Variable}' already has a source; a variable has one source — change it in the editor"
                    : $"'{link.Variable}' already has {taken.ToString(CultureInfo.InvariantCulture)} target(s), which the editor's dialog would replace — add the output in the editor"));
                continue;
            }

            var devices = snapshot.AliasDevices.Where(a => string.Equals(DeviceName(a.IncludePath), link.Device, StringComparison.Ordinal)).ToList();
            if (devices.Count == 0)
                devices = snapshot.AliasDevices.Where(a => string.Equals(DeviceName(a.IncludePath), link.Device, StringComparison.OrdinalIgnoreCase)).ToList();
            if (devices.Count == 0)
                problems.Add(Problem(link, $"the safety project has no alias device '{link.Device}' (twincat_safety_list shows them)"));
            else if (devices.Count > 1)
                problems.Add(Problem(link, $"'{link.Device}' names {devices.Count.ToString(CultureInfo.InvariantCulture)} alias devices ({string.Join(", ", devices.Select(d => d.IncludePath))})"));
            else if (devices[0].Info?.SdsId is not int sdsId)
                problems.Add(Problem(link, $"alias device '{devices[0].IncludePath}' has no readable SDSID ({devices[0].Problem ?? "no <SDSID>"})"));
            else
                resolved.Add(link with { Device = DeviceName(devices[0].IncludePath), SdsId = sdsId });
        }

        if (problems.Count > 0)
            throw new InvalidOperationException(SafetyCommandPlanner.Listed(
                $"The links do not fit group '{groupName}' as saved; nothing was changed.", problems));
        return new SafetyVariableLinkPlan(splcprojPath, groupName, salRel, salFull, resolved, File.GetLastWriteTimeUtc(salFull));
    }

    /// <summary>
    /// After the editor saved: every link must be in the group file as an alias-device usage of the variable, on the
    /// right side, with the device's SDSID. Returns the channel ids found. Throws when the file does not show them.
    /// </summary>
    public static IReadOnlyList<string> ReadBack(SafetyVariableLinkPlan plan)
    {
        if (File.GetLastWriteTimeUtc(plan.SalFullPath) == plan.SalWriteTimeUtc)
            throw new InvalidOperationException(
                $"The editor took the links, but '{plan.SalRelativePath}' was not written. The changes are in the open editor only: " +
                "save with twincat_save_project (answer a validation question in the XAE) and read them back with twincat_safety_read_io_map.");

        var usages = SafetySalParser.ParseIoUsage(File.ReadAllText(plan.SalFullPath, Encoding.UTF8));
        var found = new List<string>();
        var missing = new List<string>();
        foreach (SafetyVariableLink link in plan.Links)
        {
            var hit = usages.FirstOrDefault(u => string.Equals(u.Variable, link.Variable, StringComparison.Ordinal)
                && u.SdsId == link.SdsId && string.Equals(u.Usage, link.Side, StringComparison.Ordinal));
            if (hit is null)
                missing.Add(Problem(link, string.Create(CultureInfo.InvariantCulture,
                    $"the saved group has no {link.Side} usage of SDSID {link.SdsId} on '{link.Variable}'")));
            else
                found.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{link.Variable} {(link.FromDevice ? "<-" : "->")} {link.Device}{(link.Io is null ? "" : " | " + link.Io)}  (SDSID {hit.SdsId}, channel {hit.ChannelId})"));
        }
        if (missing.Count > 0)
            throw new InvalidOperationException(SafetyCommandPlanner.Listed(
                $"The editor took the links and saved '{plan.SalRelativePath}', but the file does not show " +
                $"{missing.Count.ToString(CultureInfo.InvariantCulture)} of {plan.Links.Count.ToString(CultureInfo.InvariantCulture)}. Check the group in the TwinSAFE editor.",
                missing));
        return found;
    }

    internal static string Describe(SafetyVariableLinkPlan plan, IReadOnlyList<string>? readBack, IReadOnlyList<string> shown)
    {
        var sb = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Group '{plan.Group}': {plan.Links.Count.ToString(CultureInfo.InvariantCulture)} variable(s) linked to alias-device IOs in the TwinSAFE editor.");
        if (readBack is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Saved and read back from {plan.SalRelativePath}:");
            foreach (string line in readBack) sb.Append("    ").AppendLine(line);
        }
        else
        {
            sb.AppendLine("  NOT saved (save=false): the links are in the open editor only. The editor shows:");
            foreach (string line in shown) sb.Append("    ").AppendLine(line);
        }
        sb.AppendLine("  The project checksum is the editor's: run 'Verify Complete Safety Project' before any download. Nothing was downloaded or activated.");
        return sb.ToString();
    }

    /// <summary>Per variable of a group file: how many usages it has as source and as target (of any kind).</summary>
    internal static IReadOnlyDictionary<string, (int Source, int Target)> VariableUsageCounts(string salXml)
    {
        var result = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        XDocument doc;
        try { doc = XDocument.Parse(salXml); }
        catch (System.Xml.XmlException ex)
        {
            throw new InvalidOperationException($"The group file is not readable XML: {ex.Message}", ex);
        }
        foreach (XElement variable in doc.Descendants().Where(e => e.Name.LocalName == "variable"))
        {
            string name = (string?)variable.Attribute("name") ?? string.Empty;
            if (name.Length == 0) continue;
            result[name] = (Count(variable, "sourceUsages"), Count(variable, "targetUsages"));
        }
        return result;

        static int Count(XElement variable, string side) =>
            variable.Elements().Where(e => e.Name.LocalName == side)
                .SelectMany(e => e.Descendants()).Count(e => e.Name.LocalName == "variableUsagesHasUsages");
    }

    private static bool IsIdentifier(string s) =>
        s.Length > 0 && (char.IsAsciiLetter(s[0]) || s[0] == '_') && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static string DeviceName(string includePath) =>
        Path.GetFileNameWithoutExtension(includePath.Replace('/', '\\').Split('\\')[^1]);

    private static string Problem(SafetyVariableLink link, string reason) => Problem(link.Number, link.Text, reason);

    private static string Problem(int number, string text, string reason) =>
        string.Create(CultureInfo.InvariantCulture, $"#{number} '{text}': {reason}");
}
