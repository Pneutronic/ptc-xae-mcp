using System.Globalization;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Issue #152 D-23: ConsumeXml returns nothing about what it applied. After the write, every leaf value of the
/// written XML must appear again in ProduceXml at the same element path (sibling indices ignored, because a
/// partial input does not repeat the siblings before the one it changes). Numbers compare by value, so
/// "#x1000", "0x1000" and "4096" are equal; other text compares case-insensitively after trimming.
/// </summary>
internal static class ConsumeXmlReadBack
{
    public static IReadOnlyList<string> Differences(string written, string readBack, int max = 20)
    {
        var writtenLeaves = Leaves(XDocument.Parse(written));
        var readValues = Leaves(XDocument.Parse(readBack))
            .GroupBy(l => l.Path, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(l => l.Value).ToList(), StringComparer.Ordinal);

        var diffs = new List<string>();
        foreach (var (path, value) in writtenLeaves)
        {
            if (!readValues.TryGetValue(path, out var candidates))
                diffs.Add($"{path}: wrote '{value}', not present in the read-back");
            else if (!candidates.Any(c => SameValue(value, c)))
                diffs.Add($"{path}: wrote '{value}', read back '{string.Join("' | '", candidates.Take(3))}'");
            if (diffs.Count >= max) break;
        }
        return diffs;
    }

    /// <summary>
    /// Issue #139: ConsumeXml replaces the whole PDO list of a box with the PDOs of the input. Returns every
    /// RxPdo/TxPdo of <paramref name="before"/> (by kind and index) that <paramref name="after"/> no longer has.
    /// </summary>
    public static IReadOnlyList<string> RemovedPdos(string before, string after)
    {
        var have = PdoKeys(XDocument.Parse(after)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        return PdoKeys(XDocument.Parse(before)).Where(p => !have.Contains(p.Key)).Select(p => p.Label).ToList();
    }

    /// <summary>
    /// Issue #139: the PDOs of <paramref name="before"/> that an input which names PDOs at all leaves out — they would
    /// be removed by the write. An input without any RxPdo/TxPdo element does not touch the PDO list: empty.
    /// </summary>
    public static IReadOnlyList<string> PdosLeftOut(string before, string input)
    {
        var given = PdoKeys(XDocument.Parse(input));
        if (given.Count == 0) return Array.Empty<string>();
        var keep = given.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        return PdoKeys(XDocument.Parse(before)).Where(p => !keep.Contains(p.Key)).Select(p => p.Label).ToList();
    }

    private static List<(string Key, string Label)> PdoKeys(XDocument doc)
    {
        var keys = new List<(string, string)>();
        if (doc.Root is null) return keys;
        foreach (var e in doc.Root.DescendantsAndSelf()
                     .Where(e => e.Name.LocalName is "RxPdo" or "TxPdo"))
        {
            string? index = e.Elements().FirstOrDefault(c => c.Name.LocalName == "Index")?.Value.Trim();
            if (string.IsNullOrEmpty(index)) continue;
            string norm = TryNumber(index, out var n) ? n.ToString(CultureInfo.InvariantCulture) : index.ToUpperInvariant();
            string? name = e.Elements().FirstOrDefault(c => c.Name.LocalName == "Name")?.Value.Trim();
            keys.Add(($"{e.Name.LocalName}:{norm}",
                      $"{e.Name.LocalName} {index}{(string.IsNullOrEmpty(name) ? "" : $" '{name}'")}"));
        }
        return keys;
    }

    private static List<(string Path, string Value)> Leaves(XDocument doc)
    {
        var leaves = new List<(string, string)>();
        if (doc.Root is null) return leaves;
        foreach (var e in doc.Root.DescendantsAndSelf())
        {
            string path = string.Join("/", e.AncestorsAndSelf().Reverse().Select(a => a.Name.LocalName));
            foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration))
                leaves.Add(($"{path}/@{a.Name.LocalName}", a.Value.Trim()));
            if (!e.HasElements && !string.IsNullOrWhiteSpace(e.Value))
                leaves.Add((path, e.Value.Trim()));
        }
        return leaves;
    }

    internal static bool SameValue(string a, string b)
    {
        if (TryNumber(a, out var x) && TryNumber(b, out var y)) return x == y;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNumber(string s, out decimal value)
    {
        s = s.Trim();
        string? hex = s.StartsWith("#x", StringComparison.OrdinalIgnoreCase) || s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? s[2..] : null;
        if (hex is not null)
        {
            bool ok = ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong u);
            value = u;
            return ok;
        }
        return decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
