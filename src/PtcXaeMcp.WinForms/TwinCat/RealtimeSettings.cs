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
internal sealed record PlcInstanceContext(string InstancePath, string TaskName, string? TaskObjectId, ulong? CycleTimeNs);

/// <summary>
/// The <c>Contexts/Context</c> of a PLC instance's ProduceXml: Id, Name (the task), ManualConfig/OTCID (the task's object id),
/// Priority and CycleTime (in ns, 10 ms = 10000000). It is a copy of the task's values. The XAE 3.1.4026.22 updates the
/// priority when the task changes, but not the cycle time; a PLC build refreshes the cycle time only when the TMC content
/// changes (not an up-to-date build, a rebuild or a reopen). A ConsumeXml replaces the whole Contexts list: a partial Context
/// strips it down to its Id, the complete list with one value changed takes exactly that value (seen live). The XAE reads the
/// contexts from the task again when the instance is disabled (ConsumeXml <c>&lt;Disabled&gt;true</c>) and enabled again
/// (<c>false</c>): the cycle time follows the task, links and the rest of the instance stay (live 3.1.4026.22, a fixture and a
/// project with 623 links); the DTE property <c>Disabled</c> does not take the value, and <c>false</c> on an active instance
/// changes nothing.
/// </summary>
internal static class PlcInstanceContextXml
{
    /// <summary>ItemType of the "&lt;PLC&gt; Instance" node below a PLC project under TIPC (live 3.1.4026.22).</summary>
    public const int InstanceItemType = 57;

    public static List<PlcInstanceContext> Parse(string? treeItemXml, string instancePath)
    {
        var list = new List<PlcInstanceContext>();
        var contexts = ContextsOf(treeItemXml);
        if (contexts is null) return list;
        foreach (var ctx in contexts.Elements("Context"))
        {
            string name = ((string?)ctx.Element("Name"))?.Trim() ?? string.Empty;
            if (name.Length == 0) continue;
            string? otcid = ((string?)ctx.Element("ManualConfig")?.Element("OTCID"))?.Trim();
            ulong? ns = ulong.TryParse((string?)ctx.Element("CycleTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) ? v : null;
            list.Add(new PlcInstanceContext(instancePath, name, otcid, ns));
        }
        return list;
    }

    /// <summary>The cycle time (ns, null = unreadable) of every context of the task, matched like <see cref="BuildCycleUpdate"/>.</summary>
    public static List<ulong?> CyclesOfTask(string? instanceXml, string taskName, string? taskObjectId) =>
        ContextsOf(instanceXml)?.Elements("Context")
            .Where(c => IsOfTask(c, taskName, taskObjectId))
            .Select(c => ulong.TryParse((string?)c.Element("CycleTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) ? v : (ulong?)null)
            .ToList() ?? [];

    /// <summary><c>&lt;TreeItem&gt;&lt;ObjectId&gt;</c> of a task's ProduceXml, e.g. "#x02010030"; null when absent.</summary>
    public static string? ObjectIdOf(string? treeItemXml)
    {
        if (string.IsNullOrWhiteSpace(treeItemXml)) return null;
        try { return ((string?)XElement.Parse(treeItemXml).Element("ObjectId"))?.Trim(); }
        catch (XmlException) { return null; }
    }

    /// <summary>
    /// The ConsumeXml payload that sets the cycle time of every context of the task (matched by ManualConfig/OTCID when both are
    /// known, else by name) to <paramref name="cycleTimeNs"/> and leaves every other element of the complete Contexts list as it
    /// is; null when no context of the task carries another cycle time.
    /// </summary>
    public static string? BuildCycleUpdate(string? instanceXml, string taskName, string? taskObjectId, ulong cycleTimeNs)
    {
        var contexts = ContextsOf(instanceXml);
        if (contexts is null) return null;
        var copy = new XElement(contexts);
        bool changed = false;
        string value = cycleTimeNs.ToString(CultureInfo.InvariantCulture);
        foreach (var ctx in copy.Elements("Context").Where(c => IsOfTask(c, taskName, taskObjectId)))
        {
            var cycle = ctx.Element("CycleTime");
            if (cycle is null || cycle.Value.Trim() == value) continue;
            cycle.Value = value;
            changed = true;
        }
        return changed ? Wrap(copy) : null;
    }

    /// <summary>The ConsumeXml payload that sets only the Disabled flag of the instance node.</summary>
    public static string DisabledPayload(bool disabled) =>
        new XElement("TreeItem", new XElement("Disabled", disabled ? "true" : "false")).ToString(SaveOptions.DisableFormatting);

    /// <summary>True when the instance's ProduceXml carries <c>&lt;Disabled&gt;true</c>; null when the flag cannot be read.</summary>
    public static bool? IsDisabled(string? instanceXml)
    {
        if (string.IsNullOrWhiteSpace(instanceXml)) return null;
        try
        {
            string? v = ((string?)XElement.Parse(instanceXml).Element("Disabled"))?.Trim();
            return v is null ? null : string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch (XmlException) { return null; }
    }

    /// <summary>The ConsumeXml payload that puts the Contexts list of <paramref name="instanceXml"/> back as it is.</summary>
    public static string? BuildRestore(string? instanceXml) => ContextsOf(instanceXml) is XElement c ? Wrap(new XElement(c)) : null;

    /// <summary>True when the Contexts lists of both XMLs are the same element for element.</summary>
    public static bool SameContexts(string? expectedPayload, string? instanceXml)
    {
        var a = ContextsOf(expectedPayload);
        var b = ContextsOf(instanceXml);
        return a is not null && b is not null && XNode.DeepEquals(Normalize(a), Normalize(b));
    }

    private static bool IsOfTask(XElement ctx, string taskName, string? taskObjectId)
    {
        string? otcid = ((string?)ctx.Element("ManualConfig")?.Element("OTCID"))?.Trim();
        if (!string.IsNullOrEmpty(otcid) && !string.IsNullOrEmpty(taskObjectId))
            return string.Equals(otcid, taskObjectId, StringComparison.OrdinalIgnoreCase);
        return string.Equals(((string?)ctx.Element("Name"))?.Trim(), taskName, StringComparison.OrdinalIgnoreCase);
    }

    private static XElement? ContextsOf(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try { return XElement.Parse(xml).Descendants("Contexts").FirstOrDefault(); }
        catch (XmlException) { return null; }
    }

    private static string Wrap(XElement contexts) =>
        new XElement("TreeItem", new XElement("TcModuleInstance", new XElement("Module", contexts))).ToString(SaveOptions.DisableFormatting);

    private static XElement Normalize(XElement e) =>
        new(e.Name, e.Attributes().OrderBy(a => a.Name.ToString()),
            e.HasElements ? e.Elements().Select(Normalize) : (object)e.Value.Trim());
}
