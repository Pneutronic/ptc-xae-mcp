using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>One real-time CPU of SYSTEM > Real-Time (TIRS) as its ProduceXml shows it. Values the XML does not carry are null.</summary>
internal sealed record RealtimeCpu(int Id, uint? BaseTime100ns, int? LoadLimit);

/// <summary>The real-time settings: the CPU affinity mask and the configured real-time CPUs.</summary>
internal sealed record RealtimeSettings(string? Affinity, int? MaxCpus, IReadOnlyList<RealtimeCpu> Cpus);

/// <summary>
/// The <c>&lt;TreeItem&gt;&lt;RTimeSetDef&gt;</c> part of the TIRS ProduceXml/ConsumeXml. Element names as the XAE 3.1.4026 writes
/// them: <c>Affinity</c>, <c>MaxCPUs</c> and <c>CPUs/CPU[@id]</c> with <c>BaseTime</c> (100 ns) and <c>LoadLimit</c> (%).
/// In the .tsproj the same value is <c>&lt;Cpu BaseTime="..."/&gt;</c>.
/// </summary>
internal static class RealtimeSettingsXml
{
    /// <summary>The real-time base time is stored per real-time CPU under TIRS.</summary>
    public const string TreePath = "TIRS";

    /// <summary>
    /// The base times the XAE 3.1.4026.22 takes through ConsumeXml, in 100 ns: 50, 62.5, 100, 125, 200, 250, 333.3, 500 µs and
    /// 1 ms. Every other value tried (e.g. 10 µs, 150 µs, 2 ms) is refused with "Not a valid value for CpuBaseTime", except 0,
    /// which the XAE takes although it is no base time; this list keeps that out.
    /// </summary>
    public static readonly IReadOnlyList<uint> AllowedBaseTimes100ns = [500, 625, 1000, 1250, 2000, 2500, 3333, 5000, 10000];

    /// <summary>The settings in <paramref name="treeItemXml"/>, or null when the XML has no RTimeSetDef.</summary>
    public static RealtimeSettings? Parse(string? treeItemXml)
    {
        if (string.IsNullOrWhiteSpace(treeItemXml)) return null;
        XElement root;
        try { root = XElement.Parse(treeItemXml); }
        catch (XmlException) { return null; }
        var def = root.Descendants("RTimeSetDef").FirstOrDefault();
        if (def is null) return null;

        var cpus = new List<RealtimeCpu>();
        foreach (var cpu in def.Element("CPUs")?.Elements("CPU") ?? [])
        {
            if (!int.TryParse((string?)cpu.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) continue;
            cpus.Add(new RealtimeCpu(
                id,
                uint.TryParse((string?)cpu.Element("BaseTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint b) ? b : null,
                int.TryParse((string?)cpu.Element("LoadLimit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) ? l : null));
        }
        return new RealtimeSettings(
            ((string?)def.Element("Affinity"))?.Trim(),
            int.TryParse((string?)def.Element("MaxCPUs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int max) ? max : null,
            cpus);
    }

    /// <summary>A ConsumeXml payload that sets only the base time of CPU <paramref name="cpuId"/>.</summary>
    public static string BuildBaseTime(int cpuId, uint baseTime100ns) =>
        new XElement("TreeItem",
            new XElement("RTimeSetDef",
                new XElement("CPUs",
                    new XElement("CPU", new XAttribute("id", cpuId.ToString(CultureInfo.InvariantCulture)),
                        new XElement("BaseTime", baseTime100ns.ToString(CultureInfo.InvariantCulture))))))
            .ToString(SaveOptions.DisableFormatting);

    /// <summary>"0.5 ms (5000 x 100 ns)"; 333.3 µs shows as 0.3333 ms.</summary>
    public static string Describe(uint? ticks) => PlcTaskCoordinator.DescribeCycle(ticks);
}

/// <summary>One task context of a PLC instance (<c>TcModuleInstance</c> of the "&lt;PLC&gt; Instance" node).</summary>
internal sealed record PlcInstanceContext(string InstancePath, string TaskName, ulong? CycleTimeNs);

/// <summary>
/// The <c>Contexts/Context</c> of a PLC instance's ProduceXml. Its <c>CycleTime</c> is in ns (10 ms = 10000000), a copy of the
/// task's cycle time that the XAE refreshes only when the PLC project is built — not when the task changes. Read-only: a
/// ConsumeXml with a partial Context strips the context down to its Id (seen live on 3.1.4026.22), so it is never written.
/// </summary>
internal static class PlcInstanceContextXml
{
    /// <summary>ItemType of the "&lt;PLC&gt; Instance" node below a PLC project under TIPC (live 3.1.4026.22).</summary>
    public const int InstanceItemType = 57;

    public static List<PlcInstanceContext> Parse(string? treeItemXml, string instancePath)
    {
        var list = new List<PlcInstanceContext>();
        if (string.IsNullOrWhiteSpace(treeItemXml)) return list;
        XElement root;
        try { root = XElement.Parse(treeItemXml); }
        catch (XmlException) { return list; }
        foreach (var ctx in root.Descendants("Contexts").Elements("Context"))
        {
            string name = ((string?)ctx.Element("Name"))?.Trim() ?? string.Empty;
            if (name.Length == 0) continue;
            ulong? ns = ulong.TryParse((string?)ctx.Element("CycleTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) ? v : null;
            list.Add(new PlcInstanceContext(instancePath, name, ns));
        }
        return list;
    }
}
