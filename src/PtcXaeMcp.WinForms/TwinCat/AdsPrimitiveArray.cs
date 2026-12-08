using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// One-dimensional arrays of primitive PLC types (ARRAY [1..6] OF BOOL, ... OF INT, ... OF LREAL) as JSON arrays.
/// TIME, TOD, DATE and DT travel as their raw unsigned value (milliseconds / seconds), LTIME as nanoseconds.
/// Outside the TWINCAT region and free of ADS types so the byte layout is unit-testable without a PLC.
/// </summary>
internal static class AdsPrimitiveArray
{
    private static readonly Regex ArrayRegex = new(
        @"^ARRAY\s*\[\s*(-?\d+)\s*\.\.\s*(-?\d+)\s*\]\s*OF\s*([A-Z_]+)$",
        RegexOptions.Compiled);

    /// <summary>Parses a normalized type name; false for anything but a one-dimensional array of a primitive (not STRING).</summary>
    public static bool TryParse(string plcType, out int count, out string element)
    {
        count = 0; element = "";
        var m = ArrayRegex.Match(plcType);
        if (!m.Success) return false;
        element = m.Groups[3].Value;
        if (ElementSize(element) == 0) return false;
        int lo = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int hi = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        count = hi - lo + 1;
        return count > 0;
    }

    public static int ElementSize(string element) => element switch
    {
        "BOOL" or "BYTE" or "USINT" or "SINT" => 1,
        "WORD" or "UINT" or "INT" => 2,
        "DWORD" or "UDINT" or "DINT" or "REAL" or "TIME" or "TOD" or "TIME_OF_DAY" or "DATE" or "DT" or "DATE_AND_TIME" => 4,
        "LWORD" or "ULINT" or "LINT" or "LREAL" or "LTIME" => 8,
        _ => 0,
    };

    public static object[] Decode(byte[] raw, string element, int count)
    {
        int size = ElementSize(element);
        if (raw.Length < size * count)
            throw new InvalidOperationException($"Expected {size * count} bytes, got {raw.Length}.");
        var result = new object[count];
        for (int i = 0; i < count; i++)
        {
            var span = raw.AsSpan(i * size, size);
            result[i] = element switch
            {
                "BOOL" => span[0] != 0,
                "BYTE" or "USINT" => span[0],
                "SINT" => (sbyte)span[0],
                "WORD" or "UINT" => BinaryPrimitives.ReadUInt16LittleEndian(span),
                "INT" => BinaryPrimitives.ReadInt16LittleEndian(span),
                "DWORD" or "UDINT" or "TIME" or "TOD" or "TIME_OF_DAY" or "DATE" or "DT" or "DATE_AND_TIME" => BinaryPrimitives.ReadUInt32LittleEndian(span),
                "DINT" => BinaryPrimitives.ReadInt32LittleEndian(span),
                "LWORD" or "ULINT" or "LTIME" => BinaryPrimitives.ReadUInt64LittleEndian(span),
                "LINT" => BinaryPrimitives.ReadInt64LittleEndian(span),
                "REAL" => Finite(BinaryPrimitives.ReadSingleLittleEndian(span)),
                "LREAL" => Finite(BinaryPrimitives.ReadDoubleLittleEndian(span)),
                _ => throw new InvalidOperationException($"Unsupported element type '{element}'."),
            };
        }
        return result;
    }

    // Same rule as the scalar path: NaN / Infinity are not valid JSON numbers.
    private static object Finite(float f) => float.IsFinite(f) ? f : f.ToString(CultureInfo.InvariantCulture);
    private static object Finite(double d) => double.IsFinite(d) ? d : d.ToString(CultureInfo.InvariantCulture);

    /// <summary>Encodes a JSON array with exactly <paramref name="count"/> elements; throws InvalidOperationException with a reason.</summary>
    public static byte[] Encode(string json, string element, int count)
    {
        JsonElement[] items;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException($"Value must be a JSON array of {element} values, e.g. [1,2,3].");
            items = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Value is not valid JSON: {ex.Message}", ex);
        }
        if (items.Length != count)
            throw new InvalidOperationException($"Expected {count} elements, got {items.Length}.");

        int size = ElementSize(element);
        var raw = new byte[size * count];
        for (int i = 0; i < count; i++)
        {
            var span = raw.AsSpan(i * size, size);
            try { EncodeOne(items[i], element, span); }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException or InvalidCastException)
            {
                throw new InvalidOperationException($"Element {i} ({items[i].GetRawText()}): not a valid {element}.", ex);
            }
        }
        return raw;
    }

    private static void EncodeOne(JsonElement e, string element, Span<byte> span)
    {
        if (element == "BOOL")
        {
            span[0] = e.ValueKind switch
            {
                JsonValueKind.True => 1,
                JsonValueKind.False => 0,
                JsonValueKind.Number when e.GetInt32() is 0 or 1 => (byte)e.GetInt32(),
                _ => throw new FormatException("BOOL needs true/false (or 0/1)."),
            };
            return;
        }
        if (e.ValueKind != JsonValueKind.Number)
            throw new FormatException("A number is required.");
        switch (element)
        {
            case "BYTE" or "USINT": span[0] = e.GetByte(); break;
            case "SINT": span[0] = (byte)e.GetSByte(); break;
            case "WORD" or "UINT": BinaryPrimitives.WriteUInt16LittleEndian(span, e.GetUInt16()); break;
            case "INT": BinaryPrimitives.WriteInt16LittleEndian(span, e.GetInt16()); break;
            case "DWORD" or "UDINT" or "TIME" or "TOD" or "TIME_OF_DAY" or "DATE" or "DT" or "DATE_AND_TIME": BinaryPrimitives.WriteUInt32LittleEndian(span, e.GetUInt32()); break;
            case "DINT": BinaryPrimitives.WriteInt32LittleEndian(span, e.GetInt32()); break;
            case "LWORD" or "ULINT" or "LTIME": BinaryPrimitives.WriteUInt64LittleEndian(span, e.GetUInt64()); break;
            case "LINT": BinaryPrimitives.WriteInt64LittleEndian(span, e.GetInt64()); break;
            case "REAL": BinaryPrimitives.WriteSingleLittleEndian(span, e.GetSingle()); break;
            case "LREAL": BinaryPrimitives.WriteDoubleLittleEndian(span, e.GetDouble()); break;
            default: throw new InvalidOperationException($"Unsupported element type '{element}'.");
        }
    }

    /// <summary>First element whose bytes differ, as "element i: wrote X, read Y"; null when equal.</summary>
    public static string? Mismatch(byte[] written, byte[] back, string element)
    {
        int size = ElementSize(element);
        int n = Math.Min(written.Length, back.Length) / Math.Max(size, 1);
        if (written.Length != back.Length)
            return $"wrote {written.Length} bytes, read {back.Length}";
        for (int i = 0; i < n; i++)
        {
            if (!written.AsSpan(i * size, size).SequenceEqual(back.AsSpan(i * size, size)))
            {
                return $"element {i}: wrote {Decode(written, element, n)[i]}, read {Decode(back, element, n)[i]}";
            }
        }
        return null;
    }
}
