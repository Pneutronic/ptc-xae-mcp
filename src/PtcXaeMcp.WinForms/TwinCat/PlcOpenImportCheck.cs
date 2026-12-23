using System.Text.RegularExpressions;
using System.Xml;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The options PlcOpenImport takes, as numbered in the type library (TCatSysManagerLib, PLCIMPORTOPTIONS). Replace and
/// Rename were swapped here until issue #163: "Replace" then created "&lt;Name&gt;_1" copies.
/// </summary>
internal static class PlcOpenConflict
{
    public const int None = 0;
    public const int Replace = 1;
    public const int Rename = 2;
    public const int Skip = 3;
}

/// <summary>
/// Read-back for twincat_plcopen_import (issue #152, B-14). The import call itself reports nothing
/// about what happened, so the top-level objects in the file are compared with a before/after
/// snapshot of the PLC tree (twincat_list_pous): new ones must appear, and objects that already
/// existed are counted as replaced / skipped / renamed according to the conflict mode. Pure.
/// </summary>
internal static class PlcOpenImportCheck
{
    // Top-level PLCopen objects: POUs, DUTs, GVLs (TwinCAT addData) and interfaces (TwinCAT addData).
    // Lower-case <interface> is a POU's declaration part and has no name — deliberately not matched.
    private static readonly HashSet<string> ObjectElements = new(StringComparer.Ordinal)
    {
        "pou", "dataType", "globalVars", "Interface",
    };

    /// <summary>Names of the top-level objects in a PLCopen XML document, in file order, without duplicates.</summary>
    public static IReadOnlyList<string> ObjectNames(string xml)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xml),
                   new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            doc.Load(reader);

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Walk(doc.DocumentElement, insideObject: false);
        return names;

        void Walk(XmlNode? node, bool insideObject)
        {
            if (node is null) return;
            bool isObject = node is XmlElement el && ObjectElements.Contains(el.LocalName) &&
                            el.GetAttribute("name") is { Length: > 0 };
            if (isObject && !insideObject)
            {
                string name = ((XmlElement)node).GetAttribute("name");
                if (seen.Add(name)) names.Add(name);
            }
            foreach (XmlNode child in node.ChildNodes)
                Walk(child, insideObject || isObject);
        }
    }

    /// <summary>
    /// The PLCopen "data" elements without content, each as "object: data name". The schema requires one element inside, so
    /// the XAE refuses the whole file (issue #163: a PROPERTY it exported as an empty element).
    /// </summary>
    public static IReadOnlyList<string> IncompleteData(string xml)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xml),
                   new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            doc.Load(reader);

        var found = new List<string>();
        foreach (XmlElement data in doc.GetElementsByTagName("data", "*").OfType<XmlElement>())
        {
            if (data.ParentNode?.LocalName != "addData" || data.ChildNodes.OfType<XmlElement>().Any()) continue;
            string owner = "the file";
            for (XmlNode? n = data.ParentNode; n is XmlElement e; n = n.ParentNode)
                if (ObjectElements.Contains(e.LocalName) && e.GetAttribute("name") is { Length: > 0 } name) { owner = name; break; }
            string kind = data.GetAttribute("name");
            found.Add($"{owner}: {kind[(kind.LastIndexOf('/') + 1)..]}");
        }
        return found;
    }

    /// <summary>
    /// Compares the file's objects with the PLC tree (non-folder entries) before and after the import.
    /// <paramref name="conflictMode"/>: a <see cref="PlcOpenConflict"/> value. An object from the file that
    /// is not in the tree afterwards, or a pre-existing object that is gone, is an error; so is a
    /// "&lt;Name&gt;_1" copy nobody asked for, and a Rename that made no copy. Objects whose tree path changed are
    /// reported as moved.
    /// </summary>
    public static Outcome Evaluate(IReadOnlyList<string> fileObjects, IReadOnlyList<PouEntry> before,
        IReadOnlyList<PouEntry> after, int conflictMode)
    {
        var beforeByName = ByName(before);
        var afterByName = ByName(after);
        var inFile = new HashSet<string>(fileObjects, StringComparer.OrdinalIgnoreCase);

        var added = fileObjects.Where(n => !beforeByName.ContainsKey(n) && afterByName.ContainsKey(n)).ToList();
        var missing = fileObjects.Where(n => !beforeByName.ContainsKey(n) && !afterByName.ContainsKey(n)).ToList();
        var conflicts = fileObjects.Where(beforeByName.ContainsKey).ToList();
        var lostConflicts = conflicts.Where(n => !afterByName.ContainsKey(n)).ToList();
        var otherNew = afterByName.Keys.Where(n => !beforeByName.ContainsKey(n) && !inFile.Contains(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var moved = conflicts
            .Where(n => afterByName.TryGetValue(n, out var a) &&
                        !string.Equals(a, beforeByName[n], StringComparison.OrdinalIgnoreCase))
            .Select(n => $"{n} ({beforeByName[n]} -> {afterByName[n]})")
            .ToList();

        // Every mode but Rename: a "<Name>_1" next to an object of the file means the XAE kept the old one and added a copy.
        var copies = conflictMode == PlcOpenConflict.Rename ? [] : otherNew.Where(IsCopyOfAFileObject).ToList();
        var copied = copies.Select(BaseName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<string> replaced = conflictMode == PlcOpenConflict.Replace ? conflicts.Where(n => !copied.Contains(n)).ToList() : [];
        List<string> skipped = conflictMode == PlcOpenConflict.Skip ? conflicts : [];
        List<string> renamedTo = conflictMode == PlcOpenConflict.Rename ? otherNew : [];

        string? error = null;
        if (fileObjects.Count == 0)
            error = "the file contains no POU, DUT, GVL or INTERFACE (nothing to import).";
        else if (missing.Count > 0)
            error = $"{missing.Count} object(s) from the file are not in the PLC tree after the import: {string.Join(", ", missing)}.";
        else if (lostConflicts.Count > 0)
            error = $"object(s) that existed before are gone after the import: {string.Join(", ", lostConflicts)}.";
        else if (copies.Count > 0)
            error = $"the XAE left the existing object(s) unchanged and created {copies.Count} cop{(copies.Count == 1 ? "y" : "ies")} instead: " +
                    $"{string.Join(", ", copies.Select(c => afterByName[c]))}. Delete the copies with twincat_plc_delete.";
        else if (conflictMode == PlcOpenConflict.Rename && renamedTo.Count < conflicts.Count)
            error = $"{conflicts.Count} object(s) already existed but the XAE created only {renamedTo.Count} renamed " +
                    $"cop{(renamedTo.Count == 1 ? "y" : "ies")}; existing objects may have been imported over: {string.Join(", ", conflicts)}.";

        var parts = new List<string> { $"added {added.Count}" };
        if (conflictMode == PlcOpenConflict.Replace) parts.Add($"replaced {replaced.Count}");
        if (conflictMode == PlcOpenConflict.Skip) parts.Add($"skipped {skipped.Count} (already existed)");
        if (conflictMode == PlcOpenConflict.Rename) parts.Add($"renamed {renamedTo.Count}{(renamedTo.Count > 0 ? $" ({string.Join(", ", renamedTo)})" : "")}");
        if (conflictMode == PlcOpenConflict.None && conflicts.Count > 0) parts.Add($"{conflicts.Count} already existed (conflictMode=None)");
        string summary = string.Join(", ", parts) +
                         (added.Count > 0 ? $" [{string.Join(", ", added)}]" : "") +
                         (conflictMode == PlcOpenConflict.Replace && replaced.Count > 0 ? $"; replaced: {string.Join(", ", replaced)} (present after the import; content not compared)" : "") +
                         (moved.Count > 0 ? $"; moved: {string.Join(", ", moved)}" : "");
        bool settled = error is null;
        return new Outcome(added, replaced, skipped, renamedTo, missing, summary, error, settled);

        bool IsCopyOfAFileObject(string n) => Regex.IsMatch(n, @"_\d+$", RegexOptions.CultureInvariant) && inFile.Contains(BaseName(n));

        static string BaseName(string n) => n[..n.LastIndexOf('_')];

        static Dictionary<string, string> ByName(IReadOnlyList<PouEntry> entries)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
                if (e.Kind != PouKind.Folder) map.TryAdd(e.Name, e.Path);
            return map;
        }
    }

    internal sealed record Outcome(
        IReadOnlyList<string> Added,
        IReadOnlyList<string> Replaced,
        IReadOnlyList<string> Skipped,
        IReadOnlyList<string> Renamed,
        IReadOnlyList<string> Missing,
        string Summary,
        string? Error,
        // True when nothing more is expected to appear (a Rename may still be creating its copies).
        bool Settled);
}
