using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The XAE's "Simulation Mode" of an I/O device (context menu of an EtherCAT master and similar devices) as it is
/// saved: the attribute <c>SimulationMode="true"</c> on the <c>&lt;Device&gt;</c> element, in the .tsproj or in the
/// device's independent .xti file under <c>_Config\IO</c>. The Automation Interface neither reads nor writes it
/// (ITcSmTreeItem has no such property and the device's ProduceXml does not contain it), so the saved file is the
/// only place to look (issue #154).
/// </summary>
internal static class DeviceSimulationModeFile
{
    /// <summary>
    /// The device name of a top-level I/O device path ("TIID^Device 1 (EtherCAT)" → "Device 1 (EtherCAT)"), or null
    /// for every other path (TIID itself, boxes and terminals below a device, other trees).
    /// </summary>
    public static string? TopLevelDeviceName(string treePath)
    {
        string[] parts = treePath.Split('^');
        return parts.Length == 2 && parts[0].Equals("TIID", StringComparison.OrdinalIgnoreCase) && parts[1].Length > 0
            ? parts[1]
            : null;
    }

    /// <summary>
    /// true / false when the device is found in the saved project (attribute present and "true" / anything else);
    /// null when the device or a file it lives in cannot be found or read.
    /// </summary>
    public static bool? Read(string tsprojPath, string deviceName)
    {
        XDocument tsproj;
        try { tsproj = XDocument.Load(tsprojPath); }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { return null; }

        string configIo = Path.Combine(Path.GetDirectoryName(tsprojPath) ?? string.Empty, "_Config", "IO");
        foreach (XElement io in tsproj.Descendants("Io"))
        {
            foreach (XElement device in io.Elements("Device"))
            {
                XElement? candidate = device;
                string? reference = (string?)device.Attribute("File");
                if (reference is not null && reference.EndsWith(".xti", StringComparison.OrdinalIgnoreCase))
                    candidate = LoadIndependentDevice(configIo, reference);
                if (candidate is null || !NameOf(candidate).Equals(deviceName, StringComparison.Ordinal)) continue;
                return string.Equals((string?)candidate.Attribute("SimulationMode"), "true", StringComparison.OrdinalIgnoreCase);
            }
        }
        return null;
    }

    private static string NameOf(XElement device) =>
        (string?)device.Element("Name") ?? (string?)device.Attribute("RemoteName") ?? string.Empty;

    private static XElement? LoadIndependentDevice(string configIo, string reference)
    {
        string? file = Find(configIo, reference);
        if (file is null) return null;
        try { return XDocument.Load(file).Descendants("Device").FirstOrDefault(); }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? Find(string root, string reference)
    {
        if (!Directory.Exists(root)) return null;
        string direct = Path.Combine(root, reference);
        if (File.Exists(direct)) return direct;
        try
        {
            return Directory.EnumerateFiles(root, Path.GetFileName(reference), SearchOption.AllDirectories)
                .OrderBy(f => f.Length)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
