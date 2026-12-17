using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Issue #135: the online state of ONE PLC project, read from the &lt;OnlineSettings&gt; of its source-project node
/// (ProduceXml of TIPC^&lt;plc&gt;^&lt;plc&gt; Project, live on TC 3.1.4026.22:
/// <c>&lt;OnlineSettings&gt;&lt;LoggedIn&gt;false&lt;/LoggedIn&gt;&lt;PlcAppState&gt;None&lt;/PlcAppState&gt;…&lt;Commands&gt;&lt;LoginCmd&gt;</c>).
/// The DTE Login command always acts on the XAE's active PLC project; this node acts on the named one.
/// </summary>
internal sealed record PlcProjectOnlineState(bool? LoggedIn, string? AppState, string? OpState)
{
    /// <summary>ConsumeXml that logs the XAE in to the PLC project whose node receives it.</summary>
    public const string LoginXml =
        "<TreeItem><IECProjectDef><OnlineSettings><Commands><LoginCmd>true</LoginCmd></Commands></OnlineSettings></IECProjectDef></TreeItem>";

    public static PlcProjectOnlineState Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return new(null, null, null);
        try
        {
            XElement? online = XDocument.Parse(xml).Descendants("OnlineSettings").FirstOrDefault();
            if (online is null) return new(null, null, null);
            string? loggedIn = online.Element("LoggedIn")?.Value.Trim();
            bool? flag = bool.TryParse(loggedIn, out bool b) ? b : null;
            return new(flag, online.Element("PlcAppState")?.Value.Trim(), online.Element("PlcOpState")?.Value.Trim());
        }
        catch (System.Xml.XmlException) { return new(null, null, null); }
    }
}

/// <summary>Issue #135: one PLC project of the solution, as twincat_login and twincat_plc_boot_autostart name it.</summary>
internal sealed record PlcProjectIdentity(string InstanceName, string ProjectName, int? AdsPort)
{
    private static readonly Regex AdsPortRegex = new(@"<AdsPort>\s*(\d+)\s*</AdsPort>", RegexOptions.Compiled);

    /// <summary>The ADS port from the ProduceXml of the TIPC^&lt;plc&gt; node (live: &lt;AdsPort&gt;852&lt;/AdsPort&gt;).</summary>
    public static int? ParseAdsPort(string? instanceXml) =>
        instanceXml is not null && AdsPortRegex.Match(instanceXml) is { Success: true } m
            && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
            ? port : null;
}

/// <summary>Issue #135: BootProjectAutostart of one PLC project (ITcPlcProject on the TIPC^&lt;plc&gt; node).</summary>
internal sealed record PlcBootAutostartResult(string PlcName, int? AdsPort, bool? Before, bool? After, bool Changed, string Message);
