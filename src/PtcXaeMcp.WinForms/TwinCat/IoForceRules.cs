using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Decides from the XAE's own XML whether a channel may be forced. Pure and fail-closed: a channel is allowed only when it
/// is proven to be a digital process data entry of a known Beckhoff digital I/O box whose links end in a PLC. Tree names are
/// never used: a renamed TwinSAFE terminal keeps its article in the device XML.
/// </summary>
internal static partial class IoForceRules
{
    /// <summary>EL/ED/EJ/EP/EPP/ER 1xxx and 2xxx: digital inputs and outputs. The safety and pulse-train articles are taken out below.</summary>
    [GeneratedRegex(@"^(?:EL|ED|EJ|EPP|EP|ER)([12])(\d)\d{2}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DigitalArticle();

    /// <summary>The channel's <c>VarDef</c>; null with the reason when the node is no channel variable.</summary>
    public static IoChannelXml? ParseChannel(string xml, out string? why)
    {
        why = null;
        XElement? def;
        try { def = XElement.Parse(xml).Element("VarDef"); }
        catch (System.Xml.XmlException ex) { why = $"its XML cannot be read ({ex.Message})"; return null; }
        if (def is null) { why = "it is no channel variable (no VarDef); give the variable below the channel, e.g. '...^Channel 1^Output'"; return null; }

        string type = ((string?)def.Element("VarType") ?? string.Empty).Trim();
        string? direction = ((string?)def.Element("VarInOut"))?.Trim();
        // The XAE writes 1 for an output and 0 (or nothing) for an input; anything else is unknown.
        if (direction is not (null or "" or "0" or "1")) { why = $"its direction '{direction}' is unknown"; return null; }
        if (!int.TryParse((string?)def.Element("VarBitSize"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bits))
        {
            why = "its size is unknown";
            return null;
        }
        string? force = def.Element("ForceValue") is { } f && f.Value.Trim().Length > 0 ? f.Value.Trim() : null;
        return new IoChannelXml(type, bits, direction == "1", force, ParseAddress(def.Element("AdsInfo")));
    }

    /// <summary>ForceValue as the XAE shows it: present only while the channel is forced, whoever set it.</summary>
    public static string? ForceValue(string xml) => ParseChannel(xml, out _)?.ForceValue;

    private static IoImageAddress? ParseAddress(XElement? info)
    {
        if (info is null) return null;
        // IndexOffset is written as a signed number; the bit pattern is the offset.
        if (!long.TryParse((string?)info.Element("IndexGroup"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long group)
            || !long.TryParse((string?)info.Element("IndexOffset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long offset)
            || !int.TryParse((string?)info.Element("AmsAddress")?.Element("AmsPort"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
            || !int.TryParse((string?)info.Element("Length"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int length)
            || port <= 0 || length <= 0)
            return null;
        return new IoImageAddress(port, unchecked((uint)group), unchecked((uint)offset), length);
    }

    /// <summary>The process data variables below a box, relative to it, as the tree names them; the tree itself does not list them.</summary>
    public static IReadOnlyList<string> ProcessDataPaths(string boxXml)
    {
        try
        {
            return XElement.Parse(boxXml).Element("EtherCAT")?.Element("Slave")?.Descendants()
                // A PDO without a sync manager is not assigned and has no variables; one of a slot lies below its module.
                .Where(e => e.Name.LocalName is "TxPdo" or "RxPdo" && e.Attribute("Sm") is not null)
                .SelectMany(pdo => pdo.Elements("Entry")
                    .Where(e => e.Element("AdsInfo") is not null && !string.IsNullOrEmpty((string?)e.Element("Name")))
                    // "A__B" is member B of the structure variable A.
                    .Select(e => (pdo.Parent is { Name.LocalName: "Module" } module ? $"{(string?)module.Element("Name")}^" : string.Empty)
                                 + $"{(string?)pdo.Element("Name")}^{((string)e.Element("Name")!).Split("__")[0]}"))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        }
        catch (System.Xml.XmlException) { return []; }
    }

    public static bool IsEtherCatSlave(string xml)
    {
        try { return XElement.Parse(xml).Element("EtherCAT")?.Element("Slave")?.Element("Info") is not null; }
        catch (System.Xml.XmlException) { return false; }
    }

    /// <summary>Null when the box is a plain digital I/O box and the channel is one of its process data entries; else the reason. <paramref name="article"/> is the product revision from the device XML.</summary>
    public static string? RefuseBox(string boxXml, IoChannelXml channel, out string article)
    {
        article = string.Empty;
        XElement root;
        try { root = XElement.Parse(boxXml); }
        catch (System.Xml.XmlException ex) { return $"the XML of its box cannot be read ({ex.Message})"; }
        var slave = root.Element("EtherCAT")?.Element("Slave");
        var info = slave?.Element("Info");
        if (slave is null || info is null) return "its box is no EtherCAT box";

        article = ((string?)info.Element("ProductRevision") ?? string.Empty).Trim();
        string typeName = ((string?)root.Element("ItemSubTypeName") ?? string.Empty).Trim();
        string shown = article.Length > 0 ? article : "unknown";

        if (EtherCatDeviceParsing.LooksLikeSafetyDevice(article, typeName) || HasSafetyData(slave))
            return $"its box ({shown}) is a TwinSAFE device or carries FSoE data; safety channels are never forced";
        if (((string?)info.Element("VendorId"))?.Trim() != "2" || article.Length == 0)
            return $"the type of its box ({shown}) cannot be determined as a Beckhoff digital I/O box";
        var match = DigitalArticle().Match(article);
        if (!match.Success)
            return $"its box ({shown}) is no digital I/O box; drives, analog, communication and other devices are locked";
        // Beckhoff numbers TwinSAFE terminals x19xx/x29xx. The article pattern above does not know every series.
        if (match.Groups[2].Value == "9")
            return $"its box ({shown}) has the number of a TwinSAFE device; safety channels are never forced";
        if (match.Groups[1].Value == "2" && match.Groups[2].Value == "5")
            return $"its box ({shown}) is a pulse train or PWM output that can drive an axis or a valve proportionally; it is locked like a drive";
        if (string.Equals(((string?)root.Element("Disabled"))?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            return $"its box ({shown}) is disabled in the project";

        if (channel.BitSize != 1 || channel.DataType is not ("BIT" or "BOOL"))
            return $"it is a {channel.DataType} with {channel.BitSize} bit; only digital channels (1 bit) can be forced so far";
        if (channel.Address is null) return "it has no ADS address, so a force could not be read back";

        string pdo = channel.IsOutput ? "RxPdo" : "TxPdo";
        bool isProcessData = slave.Descendants(pdo).Elements("Entry")
            .Any(e => ParseAddress(e.Element("AdsInfo")) is { } a && a == channel.Address);
        return isProcessData ? null
            : $"it is no process data entry of its box ({shown}), e.g. a status variable of the EtherCAT master";
    }

    private static bool HasSafetyData(XElement slave) =>
        slave.Element("TwinSAFELogic") is not null
        || slave.Descendants("Name").Any(n => n.Value.Contains("FSoE", StringComparison.OrdinalIgnoreCase)
                                              || n.Value.Contains("TwinSAFE", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The variables linked to <paramref name="channelPath"/> (or to a node above or below it) in the mapping export; the
    /// reason when one of them is not in a PLC (safety project, alias device, NC, another I/O device) or the export is unreadable.
    /// </summary>
    public static string? RefuseLinks(string mappingXml, string channelPath, out IReadOnlyList<string> linkedTo)
    {
        var found = new List<string>();
        linkedTo = found;
        XElement root;
        try { root = XElement.Parse(mappingXml); }
        catch (System.Xml.XmlException ex) { return $"the links of the project cannot be read ({ex.Message})"; }
        if (root.Name.LocalName != "VarLinks") return "the links of the project cannot be read (no VarLinks)";

        foreach (var link in root.Descendants("Link"))
        {
            if (link.Parent is not { } b || b.Name.LocalName != "OwnerB" || b.Parent is not { } a || a.Name.LocalName != "OwnerA"
                || Join(a, link, "VarA") is not { } first || Join(b, link, "VarB") is not { } second)
                return "the links of the project have an unknown format";
            if (Touches(first, channelPath)) found.Add(second);
            else if (Touches(second, channelPath)) found.Add(first);
        }
        string? foreign = found.FirstOrDefault(p => !p.StartsWith("TIPC^", StringComparison.OrdinalIgnoreCase));
        return foreign is null ? null
            : $"it is linked to '{foreign}', which is no PLC variable (safety, NC or another device)";
    }

    private static string? Join(XElement owner, XElement link, string attribute)
    {
        string? name = (string?)owner.Attribute("Name");
        string? variable = (string?)link.Attribute(attribute);
        return string.IsNullOrEmpty(name) || string.IsNullOrEmpty(variable) ? null : $"{name}^{variable}";
    }

    private static bool Touches(string linked, string channel) =>
        string.Equals(linked, channel, StringComparison.OrdinalIgnoreCase)
        || linked.StartsWith(channel + "^", StringComparison.OrdinalIgnoreCase)
        || channel.StartsWith(linked + "^", StringComparison.OrdinalIgnoreCase);

    /// <summary>The ConsumeXml payload that forces a channel; null releases it (an empty element).</summary>
    public static string ForceXml(string? value) =>
        new XElement("TreeItem", new XElement("VarDef", new XElement("ForceValue", value))).ToString(SaveOptions.DisableFormatting);
}
