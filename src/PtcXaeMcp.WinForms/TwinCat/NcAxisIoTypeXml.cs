using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The type of an NC axis as the axis <c>ProduceXml</c> carries it: <c>NcAxisDef/AxisIoType</c> (absent for a
/// standard axis), <c>NcAxisDef/Encoder/EncType</c> and <c>NcAxisDef/Drive/DrvType</c>.
/// </summary>
internal sealed record NcAxisIoType(string? IoType, string EncType, string DrvType)
{
    /// <summary>Encoder type 1 = simulation encoder (read live from ItemSubTypeName, XAE 3.1.4026).</summary>
    public const string SimulationEncoder = "1";

    /// <summary>
    /// An axis with the simulation encoder, e.g. a freshly created one. The XAE offers no Simulation Mode for it
    /// (checked live: the context-menu entry cannot be switched on such an axis).
    /// </summary>
    public bool HasSimulationEncoder => EncType == SimulationEncoder;

    public override string ToString() =>
        $"AxisIoType={IoType ?? "(none)"}, EncType={EncType}, DrvType={DrvType}";
}

/// <summary>Reads <see cref="NcAxisIoType"/> from an axis <c>ProduceXml</c> document. Pure XML, no COM.</summary>
internal static class NcAxisIoTypeXml
{
    /// <summary>The axis type, or null when the XML has no <c>NcAxisDef</c> with encoder and drive type.</summary>
    internal static NcAxisIoType? TryRead(string axisXml)
    {
        try
        {
            var def = XDocument.Parse(axisXml).Root?.Element("NcAxisDef");
            string? enc = def?.Element("Encoder")?.Element("EncType")?.Value.Trim();
            string? drv = def?.Element("Drive")?.Element("DrvType")?.Value.Trim();
            if (string.IsNullOrEmpty(enc) || string.IsNullOrEmpty(drv)) return null;
            string? io = def!.Element("AxisIoType")?.Value.Trim();
            return new NcAxisIoType(string.IsNullOrEmpty(io) ? null : io, enc, drv);
        }
        catch { return null; }
    }
}
