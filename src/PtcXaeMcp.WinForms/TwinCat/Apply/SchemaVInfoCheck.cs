namespace PtcXaeMcp.WinForms.TwinCat.Apply;

/// <summary>A schema EtherCAT node whose vInfo matches no installed device description (ESI).</summary>
internal sealed record UnresolvedVInfo(string SchemaPath, string Name, string VInfo);

/// <summary>
/// Checks every vInfo of a schema's EtherCAT tree against the installed ESI catalogue
/// (<see cref="EsiCatalogScanner"/>) before <c>twincat_apply_schema</c> creates anything (#143). A vInfo
/// passes when one of the candidates <see cref="EtherCatTopologyBuilder"/> would try with CreateChild
/// (<see cref="EtherCatVInfo.GetCreateChildVInfoCandidates(string)"/>: the vInfo, the known aliases, the bare
/// base type) names an installed device by its revision-exact vInfo, its ESI Type or its identity vInfo
/// (<c>V…_P…_R…</c>). A placeholder such as <c>unknown</c> matches nothing and is refused. Pure.
/// </summary>
internal static class SchemaVInfoCheck
{
    /// <summary>Every node (depth first, schema order) whose vInfo no installed ESI resolves.</summary>
    public static IReadOnlyList<UnresolvedVInfo> FindUnresolved(EthercatNode root, IReadOnlyList<EsiCatalogDevice> catalog)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(catalog);
        var known = KnownVInfos(catalog);
        var unresolved = new List<UnresolvedVInfo>();

        // A CX root under TIID is the IPC itself and is never created (ShouldFlattenPseudoRootNode).
        if (EtherCatTopologyBuilder.ShouldFlattenPseudoRootNode("TIID", root))
        {
            foreach (EthercatNode child in root.Children)
                Visit(child, EtherCatTopologyBuilder.CombineSchemaPath(root.Name, child.Name), known, unresolved);
        }
        else
        {
            Visit(root, root.Name, known, unresolved);
        }
        return unresolved;
    }

    /// <summary>True when an installed ESI resolves <paramref name="vInfo"/> (see the type summary).</summary>
    public static bool IsResolvable(string? vInfo, IReadOnlyList<EsiCatalogDevice> catalog) =>
        IsResolvable(vInfo, KnownVInfos(catalog));

    /// <summary>The refusal text: every offending node with its schema path and vInfo.</summary>
    public static string Describe(IReadOnlyList<UnresolvedVInfo> unresolved, string esiDirectory) =>
        $"{unresolved.Count} EtherCAT node(s) of the schema have a vInfo that matches no installed device description " +
        $"(ESI under '{esiDirectory}'); nothing was created. Fix the vInfo (twincat_list_ethercat_box_catalog lists the " +
        "installed ones), install the ESI, or remove the node from the schema:" + Environment.NewLine +
        string.Join(Environment.NewLine, unresolved.Select(u => $" - '{u.Name}' [vInfo={(u.VInfo.Length == 0 ? "<empty>" : u.VInfo)}] (schema '{u.SchemaPath}')"));

    private static void Visit(EthercatNode node, string schemaPath, HashSet<string> known, List<UnresolvedVInfo> unresolved)
    {
        if (!IsResolvable(node.VInfo, known))
            unresolved.Add(new UnresolvedVInfo(schemaPath, node.Name, node.VInfo?.Trim() ?? string.Empty));
        foreach (EthercatNode child in node.Children)
            Visit(child, EtherCatTopologyBuilder.CombineSchemaPath(schemaPath, child.Name), known, unresolved);
    }

    private static bool IsResolvable(string? vInfo, HashSet<string> known)
    {
        if (string.IsNullOrWhiteSpace(vInfo)) return false;
        return EtherCatVInfo.GetCreateChildVInfoCandidates(vInfo.Trim()).Any(c => known.Contains(c.Trim()));
    }

    // Every name an installed device can be created by: revision-exact vInfo, ESI Type, identity vInfo.
    private static HashSet<string> KnownVInfos(IReadOnlyList<EsiCatalogDevice> catalog)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (EsiCatalogDevice d in catalog)
        {
            if (!string.IsNullOrWhiteSpace(d.VInfo)) known.Add(d.VInfo.Trim());
            if (!string.IsNullOrWhiteSpace(d.Type)) known.Add(d.Type.Trim());
            if (d.VendorId is uint v && d.ProductCode is uint p && d.RevisionNo is uint r)
                known.Add(EsiCatalogScanner.IdentityVInfo(v, p, r));
        }
        return known;
    }
}
