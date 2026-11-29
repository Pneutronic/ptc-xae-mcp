namespace PtcXaeMcp.WinForms.TwinCat;

// ---- variant-management ------------------------------------------------------

internal sealed record VariantStatusResult(
    string ActiveVariant,
    IReadOnlyList<string> AvailableVariants,
    IReadOnlyList<VariantGroupEntry> Groups,
    string? RawConfigXml = null);

internal sealed record VariantGroupEntry(string Name, IReadOnlyList<string> Members);

// ---- variant-editing ----------------------------------------------------------

/// <summary>
/// A tree item's variant-relevant state in the ACTIVE variant: the values (<c>Disabled</c>, Simulation Mode) and
/// the Pv* flags that say which of its settings are stored per variant.
/// </summary>
/// <param name="IsIoDevice">An I/O device under TIID (ItemType 2), e.g. an EtherCAT master.</param>
/// <param name="Simulation">The Simulation Mode in the active variant; null while <paramref name="PvSimulation"/> is
/// off, since the XAE then keeps it only as an attribute in the project file, not in the Automation Interface.</param>
/// <param name="AxisType">The NC axis type; null for other items and for axes without encoder/drive type.</param>
internal sealed record VariantItemState(
    string Path,
    bool IsNcAxis,
    bool IsIoDevice,
    bool Disabled,
    bool? Simulation,
    NcAxisIoType? AxisType,
    bool PvDisable,
    bool PvParameter,
    bool PvLink,
    bool PvSimulation);
