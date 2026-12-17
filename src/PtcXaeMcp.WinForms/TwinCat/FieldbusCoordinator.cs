using System.Text.Json;

namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed class FieldbusCoordinator(ITwinCatSession session)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private const string EmptyJson = "{\"deviceCount\":0,\"devices\":[]}";

    public (string Summary, string Json) GetTopology() =>
        GetTopologyFull().Item1;

    public ((string Summary, string Json), FieldbusTopology Topology) GetTopologyFull()
    {
        string? error = SessionGuards.RequireOpenSolution(session);
        var empty = new FieldbusTopology(0, Array.Empty<FieldbusNode>());
        if (error is not null) return ((error, EmptyJson), empty);

        FieldbusTopology topology;
        try { topology = session.GetFieldbusTopology(); }
        catch (InvalidOperationException ex) { return (($"[Error] {ex.Message}", EmptyJson), empty); }

        if (topology.DeviceCount == 0)
            return (("No fieldbus devices found under TIID.", EmptyJson), topology);

        int total = CountNodes(topology.Devices);
        string json = JsonSerializer.Serialize(topology, JsonOpts);
        string devWord = topology.DeviceCount == 1 ? "device" : "devices";
        return (($"Found {topology.DeviceCount} fieldbus {devWord}, {total} nodes total.", json), topology);
    }

    public string GetDeviceXml(string treePath)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required.";
        if (treePath.Equals("TIID", StringComparison.OrdinalIgnoreCase))
            return "[Error] treePath must be a node under TIID (not the root).";

        string? error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        try { return session.GetDeviceXml(treePath); }
        catch (InvalidOperationException ex) { return $"[Error] {ex.Message}"; }
    }

    public string ConfigureEtherCatSlave(string treePath, string xml, bool allowRemoval = false)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required.";
        if (treePath.Equals("TIID", StringComparison.OrdinalIgnoreCase))
            return "[Error] treePath must be a node under TIID (not the root).";
        if (string.IsNullOrWhiteSpace(xml))
            return "[Error] xml is required.";

        string? error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        // Issue #139: ConsumeXml replaces the PDO list with the PDOs of the input. Read the node first, so a write
        // that leaves PDOs out is refused before anything changes, and PDOs lost anyway are reported afterwards.
        string? before = null;
        try { before = session.GetDeviceXml(treePath); }
        catch (InvalidOperationException) { /* the write below reports an unknown path itself */ }
        if (before is not null && !allowRemoval)
        {
            IReadOnlyList<string> leftOut;
            try { leftOut = ConsumeXmlReadBack.PdosLeftOut(before, xml); }
            catch (System.Xml.XmlException ex) { return $"[Error] xml is not well-formed: {ex.Message}"; }
            if (leftOut.Count > 0)
                return $"[Error] Nothing written: the XML names PDOs but leaves out {leftOut.Count} PDO(s) that '{treePath}' has now, " +
                       "and ConsumeXml would remove them: " + string.Join(", ", leftOut) +
                       ". Start from the complete XML of twincat_get_device_xml, or pass allowRemoval=true to remove them.";
        }

        try { session.ConfigureEtherCatSlave(treePath, xml); }
        catch (InvalidOperationException ex) { return $"[Error] {ex.Message}"; }

        // Issue #152 D-23: ConsumeXml says nothing about what it applied — read the node back.
        IReadOnlyList<string> diffs;
        IReadOnlyList<string> removed = Array.Empty<string>();
        try
        {
            string after = session.GetDeviceXml(treePath);
            diffs = ConsumeXmlReadBack.Differences(xml, after);
            if (before is not null) removed = ConsumeXmlReadBack.RemovedPdos(before, after);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Xml.XmlException)
        {
            return $"[Error] ConsumeXml ran on '{treePath}' and the project was saved, but the read-back failed: {ex.Message}";
        }
        string removedNote = removed.Count == 0 ? "" :
            $"\n{removed.Count} PDO(s) existed before the write and are gone now: {string.Join(", ", removed)}.";
        if (diffs.Count > 0)
            return $"[Error] ConsumeXml ran on '{treePath}' and the project was saved, but {diffs.Count} value(s) did not " +
                   "read back as written (XAE ignored or changed them):\n  " + string.Join("\n  ", diffs) + removedNote;
        if (removed.Count > 0 && !allowRemoval)
            return $"[Error] ConsumeXml ran on '{treePath}' and the project was saved, every written value read back, but" +
                   removedNote + " Restore them by writing the complete XML of twincat_get_device_xml from before the change.";
        return $"Slave '{treePath}' configured, every written value read back, project saved (Save All).{removedNote}";
    }

    private static int CountNodes(IReadOnlyList<FieldbusNode> nodes)
    {
        int total = 0;
        foreach (var n in nodes)
        {
            total += 1 + CountNodes(n.Children);
        }
        return total;
    }
}
