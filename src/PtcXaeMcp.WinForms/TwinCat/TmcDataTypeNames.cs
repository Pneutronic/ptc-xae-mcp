using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The <c>DataType</c> elements of a .tmc by name. Several types may carry one name: an event class is never the type of a
/// variable and is left out (a function block is often named like its event class), and a bare name stands for the type
/// without a <c>Namespace</c> before a library's type.
/// </summary>
internal static class TmcDataTypeNames
{
    public static Dictionary<string, XElement> Index(IEnumerable<XElement> dataTypes)
    {
        var named = dataTypes.Where(t => !t.Elements().Any(e => e.Name.LocalName == "EventId"))
            .Select(t => (Type: t, Name: t.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")))
            .Where(t => !string.IsNullOrWhiteSpace(t.Name?.Value))
            .Select(t => (t.Type, Name: t.Name!.Value.Trim(), Namespace: ((string?)t.Name.Attribute("Namespace"))?.Trim()))
            .OrderBy(t => !string.IsNullOrEmpty(t.Namespace));
        var map = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (type, name, ns) in named)
        {
            map.TryAdd(name, type);
            // A library type may be named either way.
            if (!string.IsNullOrEmpty(ns)) map.TryAdd(ns + "." + name, type);
        }
        return map;
    }

    /// <summary>
    /// The name to look up for a type reference (<c>Type</c>, <c>BaseType</c>, <c>ExtendsType</c>): its text, qualified
    /// with its <c>Namespace</c> only when the bare name stands for another type; null when there is no reference.
    /// </summary>
    public static string? Reference(IReadOnlyDictionary<string, XElement> index, XElement? reference)
    {
        if (reference is null) return null;
        string name = reference.Value.Trim();
        string? ns = ((string?)reference.Attribute("Namespace"))?.Trim();
        return !string.IsNullOrEmpty(ns) && index.TryGetValue(ns + "." + name, out var qualified)
               && index.TryGetValue(name, out var bare) && bare != qualified
            ? ns + "." + name
            : name;
    }
}
