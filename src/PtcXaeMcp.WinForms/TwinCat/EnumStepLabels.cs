using System.Globalization;
using System.Text.RegularExpressions;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>An ENUM data type read from its declaration: its name and every member with its value.</summary>
internal sealed record EnumDeclaration(string Name, IReadOnlyList<(string Member, long Value)> Members)
{
    /// <summary>
    /// The member values keyed by the qualified ('Type.Member') and the bare member name, case-insensitively, as
    /// <see cref="StepLocator.Locate"/> matches CASE labels against them.
    /// </summary>
    public IReadOnlyDictionary<string, long> LabelValues()
    {
        var values = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (member, value) in Members)
        {
            values[$"{Name}.{member}"] = value;
            values.TryAdd(member, value);
        }
        return values;
    }
}

/// <summary>
/// Issue #87: step chains whose CASE labels are ENUM members (<c>Axis_Step.HW_READY:</c>). The step number an agent
/// has (e.g. read via ADS) is the member's value, so the ENUM declaration is read to map it to the label. Pure.
/// </summary>
internal static class EnumStepLabels
{
    private static readonly Regex EnumType = new(
        @"\bTYPE\s+(?<name>[A-Za-z_]\w*)\s*:\s*\((?<body>[^()]*)\)\s*(?<base>[A-Za-z_]\w*)?\s*;?\s*END_TYPE\b",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex Member = new(
        @"^\s*(?<name>[A-Za-z_]\w*)\s*(?::=\s*(?<value>\S.*?))?\s*$",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex Literal = new(
        @"^(?:[A-Za-z_]\w*#)?(?<sign>[+-]?)(?:(?<radix>2|8|16)#)?(?<digits>[0-9A-Fa-f_]+)$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The ENUM declared in <paramref name="declaration"/>, or null when it is no ENUM or a member value is not a
    /// literal (a constant or an expression cannot be resolved without the compiler; better no answer than a wrong one).
    /// </summary>
    public static EnumDeclaration? Parse(string declaration)
    {
        string code = string.Join("\n", StepLocator.StripCommentsAndStrings(
            (declaration ?? string.Empty).Replace("\r\n", "\n").Split('\n')));
        // Attribute pragmas ({attribute 'qualified_only'}) carry no members.
        code = Regex.Replace(code, @"\{[^{}]*\}", " ");
        var m = EnumType.Match(code);
        if (!m.Success) return null;

        var members = new List<(string, long)>();
        long next = 0;
        foreach (string part in m.Groups["body"].Value.Split(','))
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
            var mm = Member.Match(part);
            if (!mm.Success) return null;
            long value = next;
            if (mm.Groups["value"].Success)
            {
                if (ParseLiteral(mm.Groups["value"].Value) is not long v) return null;
                value = v;
            }
            members.Add((mm.Groups["name"].Value, value));
            next = value + 1;
        }
        return members.Count == 0 ? null : new EnumDeclaration(m.Groups["name"].Value, members);
    }

    internal static long? ParseLiteral(string text)
    {
        var m = Literal.Match(text.Trim());
        if (!m.Success) return null;
        string digits = m.Groups["digits"].Value.Replace("_", "", StringComparison.Ordinal);
        int radix = m.Groups["radix"].Success ? int.Parse(m.Groups["radix"].Value, CultureInfo.InvariantCulture) : 10;
        try
        {
            long value = radix == 10
                ? long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture)
                : Convert.ToInt64(digits, radix);
            return m.Groups["sign"].Value == "-" ? -value : value;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { return null; }
    }

    /// <summary>
    /// The data types the step chain's labels may belong to: the prefix of every qualified label ('Axis_Step' of
    /// 'Axis_Step.OFF'), then the declared type of the selector in the POU declaration.
    /// </summary>
    public static IReadOnlyList<string> CandidateTypes(IEnumerable<string> labelsSeen, string? pouDeclaration, string selector)
    {
        var types = new List<string>();
        foreach (string label in labelsSeen)
            foreach (string part in label.Split(','))
            {
                string p = part.Trim();
                int dot = p.LastIndexOf('.');
                if (dot <= 0 || p.Contains("..", StringComparison.Ordinal)) continue;
                string type = p[..dot];
                if (Regex.IsMatch(type, @"^[A-Za-z_][\w.]*$") && !types.Contains(type, StringComparer.OrdinalIgnoreCase)) types.Add(type);
            }

        if (!string.IsNullOrWhiteSpace(pouDeclaration) && Regex.IsMatch(selector, @"^[A-Za-z_]\w*$"))
        {
            string code = string.Join("\n", StepLocator.StripCommentsAndStrings(pouDeclaration.Replace("\r\n", "\n").Split('\n')));
            var m = Regex.Match(code, $@"(?<![\w.]){Regex.Escape(selector)}\s*(?:AT\s+%\S+\s*)?:\s*(?<type>[A-Za-z_][\w.]*)\s*(?::=|;)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (m.Success)
            {
                string type = m.Groups["type"].Value;
                if (!types.Contains(type, StringComparer.OrdinalIgnoreCase)) types.Add(type);
            }
        }
        return types;
    }
}
