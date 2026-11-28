using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Reads and sets the per-variant Simulation Mode of a tree item in the <c>ProjectVariantItems</c> document
/// (<c>ITcSysManager14.ProjectVariantItems</c>). Shape, read live on XAE 3.1.4026 once the item's
/// <c>PvSimulation</c> flag is on:
/// <code>
/// &lt;Item Name="TINC^...^Axis 2" PvUseSimulation="true"&gt;
///   &lt;Variant&gt;&lt;Name&gt;Machine&lt;/Name&gt;&lt;Simulation Enable="false"/&gt;&lt;/Variant&gt;
///   &lt;Variant&gt;&lt;Name&gt;Simulation&lt;/Name&gt;&lt;Simulation Enable="true"/&gt;&lt;/Variant&gt;
/// &lt;/Item&gt;
/// </code>
/// Variants with the same settings share ONE <c>Variant</c> element with several <c>Name</c> children; setting one
/// of them splits it off. Pure XML, no COM.
/// </summary>
internal static class VariantSimulationXml
{
    private static XElement? FindItem(XDocument doc, string treePath) =>
        doc.Descendants("Item").FirstOrDefault(i =>
            string.Equals((string?)i.Attribute("Name"), treePath, StringComparison.OrdinalIgnoreCase));

    private static bool HasName(XElement variant, string name) =>
        variant.Elements("Name").Any(n => string.Equals(n.Value.Trim(), name, StringComparison.OrdinalIgnoreCase));

    private static bool? ParseEnable(XElement variant)
    {
        string? text = (string?)variant.Element("Simulation")?.Attribute("Enable");
        if (text is null) return null;
        return string.Equals(text.Trim(), "true", StringComparison.OrdinalIgnoreCase) || text.Trim() == "1";
    }

    /// <summary>The Simulation Mode of the item in <paramref name="variant"/>, or null when the document has none.</summary>
    internal static bool? TryRead(string itemsXml, string treePath, string variant)
    {
        if (string.IsNullOrWhiteSpace(itemsXml)) return null;
        try
        {
            var item = FindItem(XDocument.Parse(itemsXml), treePath);
            var v = item?.Elements("Variant").FirstOrDefault(e => HasName(e, variant));
            return v is null ? null : ParseEnable(v);
        }
        catch { return null; }
    }

    /// <summary>
    /// The document with the item's Simulation Mode set for <paramref name="variant"/> (other variants and items
    /// unchanged), or null with <paramref name="error"/> when the document has no simulation entry for the item:
    /// then the XAE does not keep a Simulation Mode for it (seen live for an NC task).
    /// </summary>
    internal static string? TrySet(string itemsXml, string treePath, string variant, bool enable, out string? error)
    {
        error = null;
        XDocument doc;
        try { doc = XDocument.Parse(itemsXml); }
        catch (Exception ex) { error = $"ProjectVariantItems is not valid XML: {ex.Message}"; return null; }

        var item = FindItem(doc, treePath);
        if (item is null || !item.Elements("Variant").Any(v => v.Element("Simulation") is not null))
        {
            error = $"ProjectVariantItems has no Simulation entry for '{treePath}', so the XAE keeps no Simulation Mode for it.";
            return null;
        }

        string text = enable ? "true" : "false";
        var shared = item.Elements("Variant").FirstOrDefault(e => HasName(e, variant));
        if (shared is not null && shared.Elements("Name").Count() == 1)
        {
            var sim = shared.Element("Simulation");
            if (sim is null) shared.Add(sim = new XElement("Simulation"));
            sim.SetAttributeValue("Enable", text);
        }
        else
        {
            // Split the variant off a shared entry (or add it): copy the shared settings, then set Simulation.
            var own = shared is null
                ? new XElement("Variant", new XElement("Name", variant))
                : new XElement("Variant", new XElement("Name", variant),
                    shared.Elements().Where(e => e.Name != "Name").Select(e => new XElement(e)));
            shared?.Elements("Name").Where(n =>
                string.Equals(n.Value.Trim(), variant, StringComparison.OrdinalIgnoreCase)).Remove();
            var sim = own.Element("Simulation");
            if (sim is null) own.Add(sim = new XElement("Simulation"));
            sim.SetAttributeValue("Enable", text);
            item.Add(own);
        }
        return doc.Declaration is null ? doc.ToString(SaveOptions.DisableFormatting)
                                       : doc.Declaration + doc.ToString(SaveOptions.DisableFormatting);
    }
}
