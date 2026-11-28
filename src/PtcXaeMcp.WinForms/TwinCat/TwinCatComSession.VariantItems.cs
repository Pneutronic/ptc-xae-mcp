namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    // ---- variant-editing: per-variant settings of tree items ------------------------
    //
    // ITcSmTreeItem9 carries the Pv* flags (PvDisable, PvParameter, PvLink, PvDefine), ITcSmTreeItem10 adds
    // PvSimulation. A flag turns the matching setting of the item into a per-variant value. Disabled is read and
    // written on the item in the active variant (CurrentProjectVariant). The Simulation Mode (context menu
    // "Simulation Mode" on an NC axis or an EtherCAT master) is not in the item's ProduceXml; with PvSimulation on,
    // it is kept per variant in ProjectVariantItems as <Simulation Enable="..."/>, which is read and written there
    // (checked live on XAE 3.1.4026: the XAE editor follows the written value, also after save).
    // Infosys: tc3_automationinterface 8204600715.

    private const int IoDeviceItemType = 2;

    private static dynamic ResolveVariantNode(object? sysMan, string treePath) =>
        LookupTreeItemOrNull(sysMan!, treePath)
            ?? throw new InvalidOperationException($"Tree path not found: {treePath}");

    private static dynamic? TryResolveAxis(object? sysMan, string treePath)
    {
        try { return ResolveAxis(sysMan, treePath); }
        catch (InvalidOperationException ex) when (ComCall.NotBusy(ex)) { return null; } // "not an axis"
    }

    public VariantItemState ReadVariantItem(string treePath) => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        object? sysMan = RequireSystemManager(dte);
        dynamic node = ResolveVariantNode(sysMan, treePath);
        return ReadVariantItemState(sysMan, node, treePath);
    }, OpenTimeout);

    private static VariantItemState ReadVariantItemState(object? sysMan, dynamic node, string treePath)
    {
        int disabled = ComCall.ReadProp(() => (int)node.Disabled, 0);
        int itemType = ComCall.ReadProp(() => (int)node.ItemType, 0);
        bool pvDisable = ComCall.ReadProp(() => (bool)node.PvDisable, false);
        bool pvParameter = ComCall.ReadProp(() => (bool)node.PvParameter, false);
        bool pvLink = ComCall.ReadProp(() => (bool)node.PvLink, false);
        bool pvSimulation = ComCall.ReadProp(() => (bool)node.PvSimulation, false);

        dynamic? axis = TryResolveAxis(sysMan, treePath);
        NcAxisIoType? axisType = null;
        if (axis is not null)
        {
            string xml = ComCall.ReadProp(() => (string?)axis.ProduceXml(false), null) ?? string.Empty;
            axisType = NcAxisIoTypeXml.TryRead(xml);
        }

        bool? simulation = null;
        if (pvSimulation)
        {
            dynamic sm = sysMan!;
            string items = ComCall.ReadProp(() => (string?)sm.ProjectVariantItems, null) ?? string.Empty;
            string variant = ComCall.ReadProp(() => (string?)sm.CurrentProjectVariant, null) ?? string.Empty;
            simulation = VariantSimulationXml.TryRead(items, treePath, variant);
        }

        // SMDS_DISABLED = 1; 2 means "disabled by the parent" and is not this item's own setting.
        return new VariantItemState(treePath, axis is not null, itemType == IoDeviceItemType, disabled == 1,
            simulation, axisType, pvDisable, pvParameter, pvLink, pvSimulation);
    }

    public void SetVariantFlags(string treePath, bool pvDisable, bool pvSimulation) => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        object? sysMan = RequireSystemManager(dte);
        dynamic node = ResolveVariantNode(sysMan, treePath);
        try
        {
            if (pvDisable) node.PvDisable = true;
            if (pvSimulation) node.PvSimulation = true;
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            throw new InvalidOperationException(
                $"Turning on the variant-dependent flag(s) of '{treePath}' failed: {ex.Message} " +
                "(per-variant item settings need TwinCAT XAE >= 3.1.4024, ITcSmTreeItem9; the Simulation Mode flag " +
                "needs ITcSmTreeItem10).", ex);
        }
        var state = AfterMutation(() => ReadVariantItemState(sysMan, ResolveVariantNode(sysMan, treePath), treePath));
        if ((pvDisable && !state.PvDisable) || (pvSimulation && !state.PvSimulation))
            throw new InvalidOperationException(
                $"The variant-dependent flag(s) of '{treePath}' did not take effect (PvDisable={state.PvDisable}, " +
                $"PvSimulation={state.PvSimulation}).");
    }, OpenTimeout);

    public void WriteVariantItemValue(string treePath, bool? disabled, bool? simulation) => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        dynamic sysMan = RequireSystemManager(dte)!;
        dynamic node = ResolveVariantNode(sysMan, treePath);

        if (disabled is { } d)
        {
            try { node.Disabled = d ? 1 : 0; }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"Setting Disabled on '{treePath}' failed: {ex.Message}", ex);
            }
        }

        if (simulation is { } sim)
        {
            string items, variant;
            try
            {
                items = (string?)sysMan.ProjectVariantItems ?? string.Empty;
                variant = (string?)sysMan.CurrentProjectVariant ?? string.Empty;
            }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"Reading ProjectVariantItems failed: {ex.Message}", ex);
            }
            string updated = VariantSimulationXml.TrySet(items, treePath, variant, sim, out string? error)
                ?? throw new InvalidOperationException($"{error} Nothing was changed for the Simulation Mode.");
            try { sysMan.ProjectVariantItems = updated; }
            catch (Exception ex) when (ComCall.NotBusy(ex))
            {
                throw new InvalidOperationException($"Writing ProjectVariantItems failed: {ex.Message}", ex);
            }
        }

        // Read back on a freshly resolved node (issue #152): the value must have landed in this variant.
        var now = AfterMutation(() => ReadVariantItemState(sysMan, ResolveVariantNode(sysMan, treePath), treePath));
        if (disabled.HasValue && now.Disabled != disabled.Value)
            throw new InvalidOperationException(
                $"Setting Disabled={disabled.Value} on '{treePath}' did not land: the read-back shows {now.Disabled}.");
        if (simulation.HasValue && now.Simulation != simulation.Value)
            throw new InvalidOperationException(
                $"Setting the Simulation Mode={simulation.Value} on '{treePath}' did not land: the read-back shows " +
                $"{(now.Simulation?.ToString() ?? "no value")}.");
    }, OpenTimeout);

    public void SaveVariantChanges() => ComBusyRetry.Run(() =>
    {
        dynamic dte = GetActiveTcDte();
        SaveAllAfterMutation(dte);
    }, OpenTimeout);
}
