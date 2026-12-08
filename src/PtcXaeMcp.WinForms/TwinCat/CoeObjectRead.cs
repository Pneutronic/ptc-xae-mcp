using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>One sub-index read live: raw bytes as hex (authoritative), the value decoded by the ESI data type when known.</summary>
internal sealed record CoeObjectValue(int SubIndex, string? Name, string? DataType, int? BitSize, string? Hex, object? Value,
    uint? AdsError, string? AdsErrorName);

internal sealed record CoeObjectReadResult(string TreePath, string SlaveType, string NetId, int Port, string Index,
    string? EsiNote, IReadOnlyList<CoeObjectValue> Values);

/// <summary>Decodes the little-endian bytes of a CoE value by its ESI data type name; null when the type is unknown.</summary>
internal static class CoeValueDecoder
{
    public static object? Decode(string? dataType, byte[] data)
    {
        if (string.IsNullOrWhiteSpace(dataType) || data.Length == 0) return null;
        string t = dataType.Trim().ToUpperInvariant();
        var span = data.AsSpan();
        try
        {
            switch (t)
            {
                case "BOOL" or "BIT": return data[0] != 0;
                case "BYTE" or "USINT" or "UINT8" or "BIT8": return data[0];
                case "SINT" or "INT8": return (sbyte)data[0];
                case "WORD" or "UINT" or "UINT16": return span.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(span) : null;
                case "INT" or "INT16": return span.Length >= 2 ? BinaryPrimitives.ReadInt16LittleEndian(span) : null;
                case "DWORD" or "UDINT" or "UINT32": return span.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(span) : null;
                case "DINT" or "INT32": return span.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(span) : null;
                case "ULINT" or "UINT64": return span.Length >= 8 ? BinaryPrimitives.ReadUInt64LittleEndian(span) : null;
                case "LINT" or "INT64": return span.Length >= 8 ? BinaryPrimitives.ReadInt64LittleEndian(span) : null;
                case "REAL" or "REAL32": return span.Length >= 4 ? Finite(BinaryPrimitives.ReadSingleLittleEndian(span)) : null;
                case "LREAL" or "REAL64": return span.Length >= 8 ? Finite(BinaryPrimitives.ReadDoubleLittleEndian(span)) : null;
            }
            if (t.StartsWith("STRING", StringComparison.Ordinal))
            {
                int end = Array.IndexOf(data, (byte)0);
                return Encoding.Latin1.GetString(data, 0, end < 0 ? data.Length : end);
            }
            if (t.StartsWith("BIT", StringComparison.Ordinal) && int.TryParse(t[3..], NumberStyles.None, CultureInfo.InvariantCulture, out int bits) && bits is > 0 and <= 7)
                return data[0] & ((1 << bits) - 1);
        }
        catch (ArgumentException) { }
        return null;
    }

    private static object Finite(float f) => float.IsFinite(f) ? f : f.ToString(CultureInfo.InvariantCulture);
    private static object Finite(double d) => double.IsFinite(d) ? d : d.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Reads CoE objects of a slave live over ADS (master NetId, EtherCAT address as port, index group 0xF302, offset
/// index &lt;&lt; 16 | subindex), one read per sub-index with the size from the ESI. Never writes.
/// </summary>
internal sealed class CoeObjectReader(IAdsRawReader coe, string target)
{
    internal const int MaxSubIndexes = 64;
    private const int UnknownSizeRead = 256;

    private static bool IsUnreachable(AdsRawReadResult r) => !r.Ok && r.AdsError is 6 or 7 or 1861 or 1864 or 1865;

    /// <param name="known">The sub-indexes the ESI declares for the object (may be empty).</param>
    /// <param name="requested">The sub-indexes to read, or null for every known one (without ESI: 0 and 1..count).</param>
    public IReadOnlyList<CoeObjectValue> Read(int index, IReadOnlyList<CoeSubIndex> known, IReadOnlyList<int>? requested)
    {
        var byNumber = new Dictionary<int, CoeSubIndex>();
        foreach (var k in known)
            if (int.TryParse(k.SubIndex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n)) byNumber[n] = k;

        var subs = new List<int>();
        if (requested is not null) subs.AddRange(requested);
        else if (byNumber.Count > 0) subs.AddRange(byNumber.Keys.OrderBy(x => x));

        var values = new List<CoeObjectValue>();
        if (requested is null && byNumber.Count == 0)
        {
            var first = ReadOne(index, 0, null);
            values.Add(first);
            int count = first.Hex is { Length: >= 2 } h ? Convert.ToInt32(h[..2], 16) : 0;
            for (int s = 1; s <= Math.Min(count, MaxSubIndexes); s++) values.Add(ReadOne(index, s, null));
        }
        else
        {
            foreach (int s in subs) values.Add(ReadOne(index, s, byNumber.GetValueOrDefault(s)));
        }

        if (values.Count > 0 && values.All(v => v.AdsError is not null) && IsUnreachable(AdsRawReadResult.Failure(values[0].AdsError!.Value, "")))
            throw new InvalidOperationException(
                $"The slave {target} did not answer: {values[0].AdsErrorName} ({values[0].AdsError}). " +
                "Is the configuration active and the slave at least in PREOP?");
        return values;
    }

    private CoeObjectValue ReadOne(int index, int sub, CoeSubIndex? info)
    {
        int size = info is { BitSize: > 0 } ? (info.BitSize + 7) / 8 : UnknownSizeRead;
        var r = coe.Read(EtherCatDeviceDetailReader.CoeGroup, ((uint)index << 16) | (uint)sub, size);
        if (!r.Ok)
            return new CoeObjectValue(sub, info?.Name, info?.DataType, info?.BitSize, null, null, r.AdsError, r.AdsErrorName);
        return new CoeObjectValue(sub, info?.Name, info?.DataType, info?.BitSize, Convert.ToHexString(r.Data),
            CoeValueDecoder.Decode(info?.DataType, r.Data), null, null);
    }
}

/// <summary>twincat_read_coe_object: validates the arguments and shapes the result as a summary line and JSON.</summary>
internal sealed class CoeObjectCoordinator(ITwinCatSession session)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>"0xF188", "F188" or decimal; null when not a number in 0..0xFFFF.</summary>
    internal static int? ParseIndex(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = text.Trim();
        bool hex = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (hex) t = t[2..];
        if (!hex && t.Any(char.IsLetter)) hex = true; // 'F188'
        return int.TryParse(t, hex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v is >= 0 and <= 0xFFFF
            ? v : null;
    }

    public string Read(string? treePath, string? index, IReadOnlyList<int>? subIndexes, int? timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required (the EtherCAT box, e.g. a TwinSAFE terminal).";
        string path = treePath.Trim();
        if (path.Equals("TIID", StringComparison.OrdinalIgnoreCase))
            return "[Error] treePath must be an EtherCAT box under TIID (not the root).";
        if (ParseIndex(index) is not int idx)
            return $"[Error] index '{index}' is not a CoE index (hex like 0xF188 or F188, or decimal, 0-65535).";
        if (subIndexes is not null)
        {
            if (subIndexes.Count == 0) return "[Error] subIndexes is empty; omit it to read the whole object.";
            if (subIndexes.Count > CoeObjectReader.MaxSubIndexes)
                return $"[Error] at most {CoeObjectReader.MaxSubIndexes} sub-indexes per call.";
            if (subIndexes.Any(s => s is < 0 or > 255)) return "[Error] a sub-index is out of range (0-255).";
        }
        string? timeoutError = AdsTimeout.Resolve(timeoutMs, out int timeout);
        if (timeoutError is not null) return timeoutError;

        string? guard = SessionGuards.RequireOpenSolution(session);
        if (guard is not null) return guard;

        CoeObjectReadResult result;
        try { result = session.ReadCoeObject(path, idx, subIndexes, timeout); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return McpErrors.EnsureError(ex.Message);
        }

        int failed = result.Values.Count(v => v.AdsError is not null);
        string summary = $"{result.SlaveType} at {result.NetId}:{result.Port}: CoE {result.Index}, {result.Values.Count} sub-index(es) read" +
                         (failed > 0 ? $", {failed} failed" : "") + (result.EsiNote is null ? "" : $" [{result.EsiNote}]");
        var sb = new StringBuilder(summary).AppendLine();
        foreach (var v in result.Values)
            sb.Append(result.Index).Append(':').Append(v.SubIndex.ToString("X2", CultureInfo.InvariantCulture)).Append("  ")
              .Append(v.Name is null ? "" : v.Name + "  ")
              .Append(v.AdsError is not null ? $"[{v.AdsErrorName} ({v.AdsError})]" : $"{v.Value ?? "-"} (0x{v.Hex})").AppendLine();
        return sb + JsonSerializer.Serialize(result, JsonOpts);
    }
}
