using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>One box of a configured or scanned EtherCAT chain, by identity (VendorId + ProductCode + RevisionNo).</summary>
internal sealed record EtherCatScanBox(int Position, string Name, long? VendorId, long? ProductCode, long? RevisionNo);

/// <summary>The configured boxes of an EtherCAT master and the boxes a scan of the same network found.</summary>
internal sealed record EtherCatScanData(
    string MasterTreePath,
    IReadOnlyList<EtherCatScanBox> Configured,
    IReadOnlyList<EtherCatScanBox> Scanned,
    string? LeftoverNote = null);

internal sealed record EtherCatScanDifference(
    int Position, string Kind, EtherCatScanBox? Configured, EtherCatScanBox? Scanned);

internal sealed record EtherCatScanComparison(
    bool Identical, IReadOnlyList<EtherCatScanDifference> Differences, bool Ambiguous = false);

/// <summary>
/// Compares the configured chain with the scanned one by position, not by box name. The chains are aligned on
/// (vendor, product): as many boxes as possible match, and among those alignments the one with the fewest gaps wins,
/// so a box or a whole station missing in the middle is one gap, not terminals of the next station spread over the
/// missing one (#180). Of equal ones, a gap that starts at a coupler is preferred.
/// </summary>
internal static class EtherCatScanComparer
{
    internal const string Missing = "missing";
    internal const string Extra = "extra";
    internal const string DifferentProduct = "different_product";
    internal const string DifferentRevision = "different_revision";

    // One matched box outweighs every possible gap; one gap outweighs where the gaps start.
    private const long MatchScore = 1L << 40, GapCost = 1L << 20;

    // A bus coupler (EK1100, EK1101-0080, EKM1101, EPP/BK1120 …) opens a station.
    private static readonly System.Text.RegularExpressions.Regex Coupler =
        new(@"(?<![A-Z0-9])(?:EKM?1[0145]\d{2}|BK1\d{3})", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static string Key(EtherCatScanBox b) =>
        b.VendorId is not null && b.ProductCode is not null ? $"{b.VendorId}:{b.ProductCode}" : $"name:{b.Name}";

    internal static EtherCatScanComparison Compare(
        IReadOnlyList<EtherCatScanBox> configured, IReadOnlyList<EtherCatScanBox> scanned)
    {
        int n = configured.Count, m = scanned.Count;
        string[] keysConfigured = configured.Select(Key).ToArray(), keysScanned = scanned.Select(Key).ToArray();

        static long Open(EtherCatScanBox b) => (Coupler.IsMatch(b.Name) ? 1 : 0) - GapCost;

        // best[i, j, g]: the score of aligning the rest from (i, j); g = 1 while a gap is open.
        var best = new long[n + 1, m + 1, 2];
        long Match(int i, int j) =>
            i < n && j < m && keysConfigured[i] == keysScanned[j] ? best[i + 1, j + 1, 0] + MatchScore : long.MinValue;
        long SkipConfigured(int i, int j, int g) =>
            i < n ? best[i + 1, j, 1] + (g == 0 ? Open(configured[i]) : 0) : long.MinValue;
        long SkipScanned(int i, int j, int g) =>
            j < m ? best[i, j + 1, 1] + (g == 0 ? Open(scanned[j]) : 0) : long.MinValue;

        for (int i = n; i >= 0; i--)
            for (int j = m; j >= 0; j--)
                if (i < n || j < m)
                    for (int g = 0; g < 2; g++)
                        best[i, j, g] = Math.Max(Match(i, j), Math.Max(SkipConfigured(i, j, g), SkipScanned(i, j, g)));

        // The partner of every configured box (-1 = none), matching as early or as late as the best score allows.
        int[] Align(bool early)
        {
            var partner = Enumerable.Repeat(-1, n).ToArray();
            int i = 0, j = 0, g = 0;
            while (i < n || j < m)
            {
                long target = best[i, j, g];
                bool canMatch = Match(i, j) == target;
                if (canMatch && (early || (SkipConfigured(i, j, g) != target && SkipScanned(i, j, g) != target)))
                {
                    partner[i++] = j++;
                    g = 0;
                }
                else
                {
                    if (SkipConfigured(i, j, g) == target) i++; else j++;
                    g = 1;
                }
            }
            return partner;
        }

        int[] match = Align(early: true);
        bool ambiguous = !match.SequenceEqual(Align(early: false));

        var differences = new List<EtherCatScanDifference>();
        int next = 0; // the first scanned box not accounted for yet
        var gapConfigured = new List<EtherCatScanBox>();

        void FlushGap(int scannedEnd)
        {
            var gapScanned = scanned.Skip(next).Take(scannedEnd - next).ToList();
            int pairs = Math.Min(gapConfigured.Count, gapScanned.Count);
            for (int k = 0; k < pairs; k++)
                differences.Add(new(gapScanned[k].Position, DifferentProduct, gapConfigured[k], gapScanned[k]));
            for (int k = pairs; k < gapConfigured.Count; k++)
                differences.Add(new(gapConfigured[k].Position, Missing, gapConfigured[k], null));
            for (int k = pairs; k < gapScanned.Count; k++)
                differences.Add(new(gapScanned[k].Position, Extra, null, gapScanned[k]));
            gapConfigured.Clear();
        }

        for (int i = 0; i < n; i++)
        {
            int j = match[i];
            if (j < 0) { gapConfigured.Add(configured[i]); continue; }
            FlushGap(j);
            next = j + 1;
            if (configured[i].RevisionNo != scanned[j].RevisionNo)
                differences.Add(new(scanned[j].Position, DifferentRevision, configured[i], scanned[j]));
        }
        FlushGap(m);

        differences.Sort((x, y) => x.Position.CompareTo(y.Position));
        return new EtherCatScanComparison(differences.Count == 0, differences, ambiguous);
    }
}

/// <summary>Numbers the projected boxes of a master as a chain for the comparison.</summary>
internal static class EtherCatScanChain
{
    /// <summary>
    /// End caps and the E-bus coupler of a CX (EK1200-5xxx) have no fixed address in the project but the scan
    /// reports the coupler with one, so a passive box is recognised by its name on both sides (#118). The scan can name
    /// the coupler without its suffix; "EK1200" as the first box of the chain is that coupler too (#180).
    /// </summary>
    internal static List<EtherCatScanBox> From(IEnumerable<EtherCatProjectedSlave> slaves)
    {
        var result = new List<EtherCatScanBox>();
        foreach (var s in slaves.Where((x, index) => !x.Passive && !EtherCatProjection.LooksPassive(x.Name)
                     && !(index == 0 && EtherCatProjection.LooksLikeCxCoupler(x.Name))))
            result.Add(new EtherCatScanBox(result.Count + 1, s.Name, s.VendorId, s.ProductCode, s.RevisionNo));
        return result;
    }
}

/// <summary>The XML side of the scan: the adapter of the target device and the ConsumeXml that starts ScanBoxes.</summary>
internal static class EtherCatScanXml
{
    /// <summary>The <c>AddressInfo</c> element (the network adapter) of an EtherCAT device's XML, or an error text.</summary>
    internal static (string? AddressInfo, string? Error) ExtractAddressInfo(string deviceXml)
    {
        const string none = "The device has no network adapter assigned (empty AddressInfo), so there is nothing to scan. " +
                            "Assign an adapter to the EtherCAT device first.";
        try
        {
            if (string.IsNullOrWhiteSpace(deviceXml)) return (null, none);
            var info = XDocument.Parse(deviceXml).Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "AddressInfo", StringComparison.OrdinalIgnoreCase));
            return info is null || !HasAdapter(info) ? (null, none) : (info.ToString(SaveOptions.DisableFormatting), null);
        }
        catch (Exception ex)
        {
            return (null, $"The device XML could not be read: {ex.Message}");
        }
    }

    // A device without an adapter still carries <Pnp><DeviceData>000000000000</DeviceData></Pnp> (live fixture), so
    // DeviceData alone proves nothing: an adapter is assigned when some other leaf holds a value other than zero.
    private static bool HasAdapter(XElement addressInfo) =>
        addressInfo.Descendants()
            .Where(e => !e.HasElements && !string.Equals(e.Name.LocalName, "DeviceData", StringComparison.OrdinalIgnoreCase))
            .Any(e => !string.IsNullOrWhiteSpace(e.Value) && e.Value.Trim().Any(c => c != '0'));

    /// <summary>
    /// The XML for ConsumeXml on the temporary device: the target's adapter plus the ScanBoxes request
    /// (Infosys shows 1; the XAE itself writes <c>true</c>/<c>false</c> into the device XML, so <c>true</c> is used).
    /// </summary>
    internal static string BuildScanXml(string addressInfo) =>
        new XElement("TreeItem",
            new XElement("DeviceDef",
                XElement.Parse(addressInfo),
                new XElement("ScanBoxes", "true"))).ToString(SaveOptions.DisableFormatting);

    internal static string TemporaryDeviceName() => "PtcScanTmp_" + Guid.NewGuid().ToString("N")[..8];
}

/// <summary>Removes what the XAE wrote to disk for the temporary scan device (<c>_Config/IO/PtcScanTmp_*</c>).</summary>
internal static class EtherCatScanLeftovers
{
    /// <summary>Null when nothing was left or it was removed; otherwise the text that names what stays.</summary>
    internal static string? Delete(string? projectDir, string tempName)
    {
        if (string.IsNullOrEmpty(projectDir) || !tempName.StartsWith("PtcScanTmp_", StringComparison.Ordinal)) return null;
        string io = Path.Combine(projectDir, "_Config", "IO");
        if (!Directory.Exists(io)) return null;
        var stuck = new List<string>();
        foreach (string entry in Directory.EnumerateFileSystemEntries(io, tempName + "*"))
        {
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stuck.Add($"{entry} ({ex.Message})");
            }
        }
        return stuck.Count == 0 ? null : "Left on disk, delete by hand: " + string.Join("; ", stuck) + ".";
    }
}
