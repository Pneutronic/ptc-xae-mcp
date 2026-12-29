using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>A &lt;Compile&gt; item of a .plcproj: its Include attribute (decoded) and its ExcludeFromBuild flag.</summary>
internal sealed record PlcCompileItem(string Include, bool Excluded);

/// <summary>
/// The &lt;Compile&gt; items of a .plcproj and their &lt;ExcludeFromBuild&gt; flag. Changes are made on the text, so that
/// everything but the one item keeps its formatting and line endings.
/// </summary>
internal static partial class PlcCompileItems
{
    [GeneratedRegex(@"<Compile\b[^<>]*?\bInclude\s*=\s*""(?<include>[^""]*)""[^<>]*?(?:/>|>(?<body>.*?)</Compile>)", RegexOptions.Singleline)]
    private static partial Regex CompileElement();

    [GeneratedRegex(@"(?<open><ExcludeFromBuild>)(?<value>[^<]*)(?<close></ExcludeFromBuild>)")]
    private static partial Regex Flag();

    public static IReadOnlyList<PlcCompileItem> Parse(string plcproj) =>
        CompileElement().Matches(plcproj).Select(m => new PlcCompileItem(IncludeOf(m), IsExcluded(m))).ToList();

    private static string IncludeOf(Match m) => Uri.UnescapeDataString(WebUtility.HtmlDecode(m.Groups["include"].Value));

    private static bool IsExcluded(Match element) =>
        Flag().Match(element.Value) is { Success: true } flag
        && string.Equals(flag.Groups["value"].Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static string Stem(string include)
    {
        string path = include.Replace('/', '\\');
        int dot = path.LastIndexOf('.');
        return dot > path.LastIndexOf('\\') ? path[..dot] : path;
    }

    /// <summary>
    /// The item of the object at <paramref name="relativeStem"/> (folders and name, without extension). When several
    /// files share the stem, the one with <paramref name="extension"/> counts; null when none or still several.
    /// </summary>
    public static PlcCompileItem? Find(string plcproj, string relativeStem, string? extension)
    {
        var matches = Parse(plcproj).Where(i => string.Equals(Stem(i.Include), relativeStem, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count > 1 && extension is not null)
            matches = matches.Where(i => i.Include.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>The .plcproj text with the flag of one item set; unchanged when it already says so.</summary>
    public static string SetExcluded(string plcproj, string include, bool exclude)
    {
        var element = CompileElement().Matches(plcproj).FirstOrDefault(m => string.Equals(IncludeOf(m), include, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The .plcproj has no <Compile Include=\"{include}\"> item.");
        if (IsExcluded(element) == exclude) return plcproj;

        string value = exclude ? "true" : "false";
        string text = element.Value;
        string newline = plcproj.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int lineStart = plcproj.LastIndexOf('\n', element.Index) + 1;
        string indent = plcproj[lineStart..element.Index];
        if (indent.Trim().Length > 0) indent = string.Empty;

        if (Flag().IsMatch(text))
            text = Flag().Replace(text, m => m.Groups["open"].Value + value + m.Groups["close"].Value, 1);
        else if (!element.Groups["body"].Success)
            text = $"{text[..^2].TrimEnd()}>{newline}{indent}  <ExcludeFromBuild>{value}</ExcludeFromBuild>{newline}{indent}</Compile>";
        else
        {
            // Before </Compile>, on its own line when the closing tag has one.
            int close = text.LastIndexOf("</Compile>", StringComparison.Ordinal);
            int closeLine = text.LastIndexOf('\n', close) + 1;
            string flag = $"<ExcludeFromBuild>{value}</ExcludeFromBuild>";
            if (closeLine > 0 && text[closeLine..close].Trim().Length == 0)
            {
                var child = Regex.Match(text, @"\n([ \t]*)<(?!/)");
                string childIndent = child.Success ? child.Groups[1].Value : indent + "  ";
                text = text.Insert(closeLine, childIndent + flag + newline);
            }
            else text = text.Insert(close, flag);
        }
        return string.Concat(plcproj.AsSpan(0, element.Index), text, plcproj.AsSpan(element.Index + element.Length));
    }

    /// <summary>The names (file stems) of the excluded objects of a .plcproj; empty when it cannot be read.</summary>
    public static IReadOnlySet<string> ExcludedNames(string plcprojPath)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var item in Parse(File.ReadAllText(plcprojPath)).Where(i => i.Excluded))
                names.Add(Path.GetFileNameWithoutExtension(item.Include.Replace('\\', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return names;
    }

    /// <summary>Whether the .plcproj of the PLC with that tree name lists the object as excluded.</summary>
    public static bool IsExcludedObject(string? slnPath, string plcName, string objectName) =>
        !string.IsNullOrEmpty(slnPath) && PlcSourceFiles.DeclaredPlcProjects(slnPath)
            .Where(p => string.Equals(p.PlcName, plcName, StringComparison.OrdinalIgnoreCase))
            .Any(p => ExcludedNames(p.PlcprojPath).Contains(objectName));

    /// <summary>Applies file edits, keeping a file's byte order mark or its absence; a new file gets one.</summary>
    public static void ApplyEdits(IReadOnlyList<SolutionFileEdit> edits)
    {
        foreach (var edit in edits)
        {
            byte[]? bytes = File.Exists(edit.Path) ? File.ReadAllBytes(edit.Path) : null;
            string? current = bytes is null ? null : File.ReadAllText(edit.Path);
            string next = edit.Transform(current);
            if (current is not null && string.Equals(current, next, StringComparison.Ordinal)) continue;
            bool bom = bytes is null || bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            File.WriteAllText(edit.Path, next, new UTF8Encoding(bom));
        }
    }
}
