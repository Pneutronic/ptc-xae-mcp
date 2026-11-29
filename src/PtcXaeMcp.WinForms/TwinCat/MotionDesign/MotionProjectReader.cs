using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat.MotionDesign;

/// <summary>One axis of a Motion Designer project, as a summary.</summary>
internal sealed record MotionAxisSummary(
    string Name, string Kind, string? Loadcase, string? Configuration, IReadOnlyDictionary<string, string> LoadcaseValues,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Motion, int ForceSections, int MassSections, string? Drive,
    IReadOnlyList<string> DriveAccessories, string? Motor, string? MotorBrake, string? Gearbox, IReadOnlyList<string> Transmissions, string? OverallGearRatio, string? FeedConstant);

/// <summary>One DC link (drive group with its supply) and its axes.</summary>
internal sealed record MotionDcLinkSummary(
    string Name, string? DriveGroup, string? Supply, string? Voltage, IReadOnlyList<string> AdditionalModules, IReadOnlyList<MotionAxisSummary> Axes);

/// <summary>A Motion Designer project summary.</summary>
internal sealed record MotionProjectSummary(string? ProjectName, string? Version, string Source, IReadOnlyList<MotionDcLinkSummary> DcLinks);

/// <summary>
/// Reads a Motion Designer project (.tnzip archive, .tcmdproj with its config.xml, or config.xml itself) into a summary.
/// Customer and user contact blocks are skipped on purpose (personal data).
/// </summary>
internal static class MotionProjectReader
{
    /// <summary>Largest config.xml read from an archive (a real project is well below 1 MB).</summary>
    public const long MaxConfigBytes = 32L * 1024 * 1024;

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
    };

    /// <summary>The summary, or an error text starting with "[Error]".</summary>
    public static (MotionProjectSummary? Summary, string? Error) Read(string path)
    {
        if (!File.Exists(path)) return (null, $"[Error] File not found: {path}");
        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            XDocument doc;
            string source;
            if (ext is ".tnzip" or ".zip")
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.Entries
                    .Where(e => e.FullName.Replace('\\', '/').EndsWith("/config.xml", StringComparison.OrdinalIgnoreCase)
                                || e.FullName.Equals("config.xml", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.FullName.Length).FirstOrDefault();
                if (entry is null) return (null, $"[Error] {path} contains no Motion Designer config.xml (is it a Motion Designer archive?).");
                if (entry.Length > MaxConfigBytes) return (null, $"[Error] config.xml in {path} is larger than {MaxConfigBytes / (1024 * 1024)} MB.");
                using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, ReaderSettings);
                doc = XDocument.Load(reader);
                source = entry.FullName;
            }
            else
            {
                string config = ext == ".tcmdproj" ? Path.Combine(Path.GetDirectoryName(path) ?? ".", "config.xml") : path;
                if (!File.Exists(config)) return (null, $"[Error] {config} not found next to the .tcmdproj.");
                using var reader = XmlReader.Create(config, ReaderSettings);
                doc = XDocument.Load(reader);
                source = config;
            }

            if (doc.Root?.Name.LocalName != "TcMDProject")
                return (null, $"[Error] {path} is not a Motion Designer project (root element '{doc.Root?.Name.LocalName}', expected TcMDProject).");
            return (Summarize(doc.Root, source), null);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return (null, $"[Error] Cannot read {path}: {ex.Message}");
        }
    }

    internal static MotionProjectSummary Summarize(XElement root, string source) => new(
        (string?)root.Element("ProjectName"),
        (string?)root.Attribute("Version"),
        source,
        root.Elements("DClinks").Elements("TcMDDClink").Select(DcLink).ToList());

    private static MotionDcLinkSummary DcLink(XElement dc)
    {
        var props = Values(dc.Element("Properties"));
        return new MotionDcLinkSummary(
            (string?)dc.Element("Name") ?? "",
            props.GetValueOrDefault("DriveGroup"),
            props.GetValueOrDefault("PowerSupplyType"),
            props.GetValueOrDefault("UMain"),
            dc.Elements("AdditionalModules").Elements("AdditionalModule").Select(m => (string?)m.Element("OrderCode") ?? "").ToList(),
            dc.Elements("Axes").Elements().Select(Axis).ToList());
    }

    private static MotionAxisSummary Axis(XElement axis)
    {
        var loadcase = axis.Element("LoadcaseBlock")?.Elements().FirstOrDefault();
        var motion = axis.Element("TrajectoryBlock")?.Element("Sections")?.Elements()
            .Select(s =>
            {
                var values = new Dictionary<string, string>(Values(s)) { ["section"] = s.Name.LocalName };
                if ((string?)s.Attribute("GroupType") is { } group) values["groupType"] = group;
                if ((string?)s.Element("Name") is { Length: > 0 } name) values["name"] = name;
                return (IReadOnlyDictionary<string, string>)values;
            }).ToList() ?? [];
        var motorOptions = Values(axis.Element("MotorAddData")?.Element("OrderCodeConfiguration"));

        return new MotionAxisSummary(
            (string?)axis.Element("Name") ?? "",
            axis.Name.LocalName switch { "TcMDRotAxis" => "rotary motor", "TcMDLinAxis" => "linear motor", var n => n },
            loadcase?.Name.LocalName,
            (string?)loadcase?.Attribute("Configuration") switch { "1" => "horizontal", "2" => "vertical", var c => c },
            Values(loadcase),
            motion,
            axis.Element("ForceBlock")?.Element("Sections")?.Elements().Count() ?? 0,
            axis.Element("MassBlock")?.Element("Sections")?.Elements().Count() ?? 0,
            (string?)axis.Element("Drive")?.Element("UniqueOrderCode") ?? (string?)axis.Element("Drive")?.Element("OrderCode"),
            axis.Element("Drive")?.Element("ChildElements")?.Elements("Child").Select(c => (string?)c.Element("OrderCode") ?? "").ToList() ?? [],
            (string?)axis.Element("MotorAddData")?.Element("UniqueOrderCode"),
            motorOptions.GetValueOrDefault("BrakingOption"),
            (string?)axis.Element("Gearbox")?.Element("UniqueOrderCode"),
            axis.Element("Transmissions")?.Elements()
                .Select(t => t.Name.LocalName + " " + string.Join(", ", Values(t).Select(kv => $"{kv.Key}={kv.Value}"))).ToList() ?? [],
            (string?)axis.Element("OverallGearRatio"),
            (string?)axis.Element("Feedconstant"));
    }

    /// <summary>The parameters of a block as "value unit" by property name (numbers, enums and plain values).</summary>
    private static Dictionary<string, string> Values(XElement? block)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (block is null) return result;
        foreach (var p in block.Elements("Parameter"))
        {
            string? name = (string?)p.Element("PropertyName");
            if (string.IsNullOrEmpty(name)) continue;
            var value = p.Element("Value");
            string text = value is null ? ""
                : value.Element("NumberNode")?.Element("Content")?.Value
                  ?? value.Element("Enum")?.Value
                  ?? (value.HasElements ? string.Join(" ", value.Descendants().Where(d => !d.HasElements).Select(d => d.Value)) : value.Value);
            string unit = (string?)p.Element("Unit") ?? "";
            result[name] = unit.Length > 0 ? $"{text.Trim()} {unit}" : text.Trim();
        }
        return result;
    }
}
