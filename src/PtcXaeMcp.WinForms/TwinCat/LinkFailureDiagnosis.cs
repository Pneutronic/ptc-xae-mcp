using System.Globalization;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Type, size and direction of one variable item, read from the <c>&lt;VarDef&gt;</c> of its
/// <c>ITcSmTreeItem.ProduceXml</c> (e.g. <c>&lt;VarType&gt;INT&lt;/VarType&gt;&lt;VarBitSize&gt;16&lt;/VarBitSize&gt;
/// &lt;VarInOut&gt;0&lt;/VarInOut&gt;</c>).
/// </summary>
/// <param name="TypeName">Text of <c>VarType</c> (BIT, INT, REAL32, …).</param>
/// <param name="BitSize"><c>VarBitSize</c>.</param>
/// <param name="InOut"><c>VarInOut</c>: 0 input, 1 output; other values are kept as read.</param>
internal sealed record VariableInfo(string TypeName, int BitSize, int InOut)
{
    public string Direction => InOut switch
    {
        0 => "input",
        1 => "output",
        _ => $"direction {InOut.ToString(CultureInfo.InvariantCulture)}",
    };

    /// <summary>Null when the XML has no usable <c>VarDef</c> (the node is not a variable, or the XML is unreadable).</summary>
    public static VariableInfo? TryParse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            XElement? def = XDocument.Parse(xml).Descendants("VarDef").FirstOrDefault();
            string? type = def?.Element("VarType")?.Value.Trim();
            if (string.IsNullOrEmpty(type)) return null;
            if (!int.TryParse(def!.Element("VarBitSize")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bits)
                || !int.TryParse(def.Element("VarInOut")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int inOut))
                return null;
            return new VariableInfo(type, bits, inOut);
        }
        catch (System.Xml.XmlException) { return null; }
    }
}

/// <summary>What a tree lookup of one <c>LinkVariables</c> argument found.</summary>
/// <param name="ItemType">TREEITEMTYPE of the node; -1 when it was not found or not readable.</param>
/// <param name="Variable">Null when the node is not found or has no readable variable definition.</param>
/// <param name="ResolvedPrefix">#138: for a path that was not found, the deepest leading part that still resolves.</param>
/// <param name="PrefixChildren">#138: the names of the children of <paramref name="ResolvedPrefix"/>.</param>
internal sealed record LinkEndpoint(string Path, bool Found, int ItemType, VariableInfo? Variable,
    string? ResolvedPrefix = null, IReadOnlyList<string>? PrefixChildren = null)
{
    public static LinkEndpoint Missing(string path) => new(path, false, -1, null);

    public static LinkEndpoint Missing(string path, string? resolvedPrefix, IReadOnlyList<string>? prefixChildren) =>
        new(path, false, -1, null, resolvedPrefix, prefixChildren);
}

/// <summary>
/// Turns a failed <c>ITcSysManager::LinkVariables</c> into a message that names the cause.
/// Only states what the probed items and the HRESULT show; whatever cannot be read stays out of the
/// message instead of being guessed.
/// </summary>
internal static class LinkFailureDiagnosis
{
    public const int ItemNotFound = unchecked((int)0x98510001);
    public const int InvalidItemType = unchecked((int)0x98510002);
    public const int MismatchingItems = unchecked((int)0x98510004);
    public const int InvalidArg = unchecked((int)0x80070057);

    /// <summary>TREEITEMTYPE_VARIABLE: the only item type LinkVariables accepts.</summary>
    public const int VariableItemType = 7;

    public static string? CodeName(int hresult) => hresult switch
    {
        ItemNotFound => "TSM_E_ITEMNOTFOUND",
        InvalidItemType => "TSM_E_INVALIDITEMTYPE",
        MismatchingItems => "TSM_E_MISMATCHINGITEMS",
        InvalidArg => "E_INVALIDARG",
        _ => null,
    };

    /// <summary>The HRESULT behind a COM call made through <c>dynamic</c> (unwraps the reflection wrapper).</summary>
    public static int HResultOf(Exception ex) =>
        ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner.HResult : ex.HResult;

    /// <summary>Most children listed for the deepest resolved node (#138).</summary>
    public const int MaxChildrenListed = 25;

    // #138: name how far the path resolved and what lies there, so a missing module node (e.g. EP6228:
    // box^Module 2 (DeviceState Inputs)^DeviceState Inputs^State Ch1) shows up without trial and error.
    internal static string DescribeMissing(LinkEndpoint e)
    {
        string text = $"'{e.Path}' does not resolve to a tree item.";
        if (e.ResolvedPrefix is null) return text;
        string rest = e.Path.Length > e.ResolvedPrefix.Length + 1 ? e.Path[(e.ResolvedPrefix.Length + 1)..] : "";
        string next = rest.Split('^')[0];
        text += $" It resolves up to '{e.ResolvedPrefix}'; the next segment '{next}' is not one of its children";
        var children = e.PrefixChildren ?? Array.Empty<string>();
        string instanceHint = IsPlcInstance(e.ResolvedPrefix) ? PlcInstanceHint(children) : "";
        if (children.Count == 0) return text + " (it has none that could be read)." + instanceHint;
        text += ": " + string.Join(", ", children.Take(MaxChildrenListed).Select(c => $"'{c}'")) +
                (children.Count > MaxChildrenListed ? $", … ({children.Count} in all)." : ".");
        if (children.Any(c => c.StartsWith("Module ", StringComparison.OrdinalIgnoreCase)))
            text += " This device keeps its process data in slot modules: put the 'Module n (...)' node between the box and the PDO.";
        return text + instanceHint;
    }

    /// <summary>The path form of a PLC variable in the process image.</summary>
    public const string PlcVariablePathForm = "TIPC^<PLC>^<PLC> Instance^<task reference> Inputs|Outputs^<symbol>";

    // "TIPC^<plc>^<plc> Instance"
    private static bool IsPlcInstance(string path)
    {
        string[] s = path.Split('^');
        return s.Length == 3 && Root(path) == "TIPC" && s[2].EndsWith(" Instance", StringComparison.OrdinalIgnoreCase);
    }

    private static string PlcInstanceHint(IReadOnlyList<string> children) =>
        children.Any(Schema.LinkCandidates.IsImageFolderName)
            ? " The process-image nodes are named after the task reference in the PLC project, not after the system task."
            : " The PLC instance shows no process-image nodes: build the PLC (twincat_build_plc), then call " +
              "twincat_plc_refresh_contexts, then link again.";

    /// <summary>
    /// #138: a terminal's PDO nodes are not listed by ChildCount/Child(i) (live: EL1008, EL3174 report ChildCount 0,
    /// although '…^Channel 1^Input' resolves). Their names come from the device XML instead: the PDOs assigned to a
    /// sync manager (all PDOs when no assignment is listed) and the names of slot modules.
    /// </summary>
    public static IReadOnlyList<string> ChildNamesFromDeviceXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return Array.Empty<string>();
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { return Array.Empty<string>(); }
        var names = new List<string>();
        foreach (var module in doc.Descendants().Where(e => e.Name.LocalName == "Module"))
        {
            string? n = module.Elements().FirstOrDefault(c => c.Name.LocalName == "Name")?.Value.Trim();
            if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
        }
        var assigned = doc.Descendants().Where(e => e.Name.LocalName.StartsWith("Sm", StringComparison.Ordinal))
            .Elements().Where(e => e.Name.LocalName == "Pdo")
            .Select(e => long.TryParse(e.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : -1)
            .Where(v => v >= 0).ToHashSet();
        foreach (var pdo in doc.Descendants().Where(e => e.Name.LocalName is "RxPdo" or "TxPdo"))
        {
            string? index = pdo.Elements().FirstOrDefault(c => c.Name.LocalName == "Index")?.Value.Trim();
            long idx = index is not null && index.StartsWith("#x", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(index[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long h) ? h : -1;
            if (assigned.Count > 0 && !assigned.Contains(idx)) continue;
            string? n = pdo.Elements().FirstOrDefault(c => c.Name.LocalName == "Name")?.Value.Trim();
            if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
        }
        return names;
    }

    /// <summary>The message used when nothing more than the code is known.</summary>
    public static string Fallback(int hresult, string comMessage)
    {
        string code = CodeName(hresult) is { } name
            ? $"{name} 0x{(uint)hresult:X8}"
            : $"0x{(uint)hresult:X8}";
        return $"LinkVariables failed: {comMessage} ({code})";
    }

    public static string Describe(int hresult, string comMessage, LinkEndpoint first, LinkEndpoint second)
    {
        switch (hresult)
        {
            case ItemNotFound:
            {
                var missing = new[] { first, second }.Where(e => !e.Found).ToList();
                if (missing.Count == 0) break;
                return $"LinkVariables failed (TSM_E_ITEMNOTFOUND): " +
                       string.Join(" ", missing.Select(DescribeMissing)) +
                       " I/O paths (TIID^...) come from twincat_get_fieldbus_topology; a PLC variable is " +
                       PlcVariablePathForm + ".";
            }
            case InvalidItemType:
            {
                var notVariables = new[] { first, second }
                    .Where(e => e.Found && e.ItemType != VariableItemType).ToList();
                if (notVariables.Count == 0) break;
                return $"LinkVariables failed (TSM_E_INVALIDITEMTYPE): " +
                       string.Join(" ", notVariables.Select(e =>
                           $"'{e.Path}' is not a variable (item type {e.ItemType.ToString(CultureInfo.InvariantCulture)}, " +
                           $"variables are {VariableItemType}).")) +
                       " Link the variable below the terminal or task node, not the node itself.";
            }
            case MismatchingItems:
            {
                if (first.Variable is not { } a || second.Variable is not { } b) break;
                string text =
                    $"LinkVariables refused the link: {Describe(first.Path, a)},{Describe(second.Path, b)}.";
                if (a.TypeName != b.TypeName || a.BitSize != b.BitSize)
                    text += $" The terminal maps this channel as {TerminalTypeOf(first, second)}: change its process data / PDO " +
                            $"assignment, or link a {TerminalTypeOf(first, second)} variable (or pass bitOffset/size for a partial link).";
                if (a.InOut == b.InOut && a.InOut is 0 or 1 && SameSide(first.Path, second.Path))
                    text += $" Both are {a.Direction}s: inputs link to outputs only.";
                return text;
            }
        }
        return Fallback(hresult, comMessage);
    }

    private static string Describe(string path, VariableInfo v) =>
        $"'{path}' is {v.TypeName} ({v.BitSize.ToString(CultureInfo.InvariantCulture)} bit, {v.Direction})";

    // The "terminal maps this channel as <type>" sentence names the IO-side type. When neither
    // side is under TIID there is no terminal, so the first variable's type is the reference.
    private static string TerminalTypeOf(LinkEndpoint first, LinkEndpoint second)
    {
        if (IsIoPath(first.Path)) return first.Variable!.TypeName;
        if (IsIoPath(second.Path)) return second.Variable!.TypeName;
        return first.Variable!.TypeName;
    }

    private static bool IsIoPath(string path) => Root(path) == "TIID";

    // Two variables on the same side (both under TIID, both under TIPC) with the same direction are an
    // input/input or output/output pair; across the I/O and the task side the same direction is the
    // normal pairing, so no direction claim is made there.
    private static bool SameSide(string a, string b) => Root(a) == Root(b);

    private static string Root(string path)
    {
        int caret = path.IndexOf('^');
        return (caret < 0 ? path : path[..caret]).Trim().ToUpperInvariant();
    }
}
