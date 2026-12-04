using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>The slave (or the route to it) did not answer the first read of 0x10F3: not a per-message problem.</summary>
internal sealed class DiagHistoryUnreachableException(string message) : InvalidOperationException(message);

/// <summary>One parameter of a diagnosis message: kind (dataType, byteArray, ascii, unicode, textId), value and raw bytes.</summary>
internal sealed record DiagHistoryParameter(string Kind, string? DataType, object? Value, string Hex);

/// <summary>
/// One entry of the diagnosis history. <see cref="Text"/> is the ESI message with the parameters filled in, as the XAE's
/// Diag History tab shows it; <see cref="Hex"/> is the raw message and stays authoritative.
/// </summary>
internal sealed record DiagHistoryMessage(
    int SubIndex, string Type, string DiagCode, string TextId, string? Text, string? Template, ulong TimestampNs,
    string? Time, bool LocalTime, bool? Acknowledged, IReadOnlyList<DiagHistoryParameter> Parameters, string Hex,
    string? Note);

/// <summary>A read of 0x10F3 that failed (an ADS / SDO abort), with the subindex it concerned.</summary>
internal sealed record DiagHistoryReadError(int SubIndex, uint Code, string Name);

/// <summary>Result of twincat_read_diag_history: header of 0x10F3, messages newest first, read errors, ESI note.</summary>
internal sealed record DiagHistoryResult(
    string TreePath, string SlaveType, string NetId, int Port, int MaximumMessages, int NewestMessage,
    int NewestAcknowledgedMessage, bool? NewMessagesAvailable, string? Flags, string? EsiNote, int Read,
    IReadOnlyList<DiagHistoryMessage> Messages, IReadOnlyList<DiagHistoryReadError> Errors);

/// <summary>What <see cref="DiagHistoryReader"/> reads from the slave; the COM part adds tree path, address and ESI note.</summary>
internal sealed record DiagHistoryReadout(
    int MaximumMessages, int NewestMessage, int NewestAcknowledgedMessage, bool? NewMessagesAvailable, string? Flags,
    int Read, IReadOnlyList<DiagHistoryMessage> Messages, IReadOnlyList<DiagHistoryReadError> Errors);

/// <summary>
/// Reads the Diagnosis History object 0x10F3 (ETG.1020) of an EtherCAT slave over CoE: the master's AMS NetId, the slave's
/// EtherCAT address as port, index group 0xF302, index offset = index &lt;&lt; 16 | subindex. Subindex 1 = maximum messages,
/// 2 = subindex of the newest message, 3 = subindex of the newest acknowledged message, 4 = new messages available,
/// 5 = flags, 6 … 5 + maximum = the messages as a ring buffer. Never writes (acknowledging would write subindex 3).
/// </summary>
internal sealed class DiagHistoryReader(IAdsRawReader coe, IReadOnlyDictionary<int, string> texts, string target)
{
    internal const int Index = 0x10F3;
    internal const int FirstMessageSubIndex = 6;
    private const int MessageReadLength = 512;

    private static uint Offset(int subIndex) => ((uint)Index << 16) | (uint)subIndex;

    private static bool IsUnreachable(AdsRawReadResult r) => !r.Ok && r.AdsError is 6 or 7 or 1861 or 1864 or 1865;

    /// <summary>Reads the header and up to <paramref name="limit"/> messages (default: all), newest first.</summary>
    public DiagHistoryReadout Read(int? limit)
    {
        var errors = new List<DiagHistoryReadError>();

        var max = coe.Read(EtherCatDeviceDetailReader.CoeGroup, Offset(1), 8);
        if (IsUnreachable(max))
            throw new DiagHistoryUnreachableException(
                $"The slave {target} did not answer: {max.ErrorText}. Is the configuration active and the slave at least in PREOP?");
        if (!max.Ok || max.Data.Length < 1)
            throw new InvalidOperationException(
                $"The slave {target} has no readable Diagnosis History (CoE 0x10F3:01): " +
                (max.Ok ? "empty answer." : $"{max.ErrorText}.") +
                " Not every slave implements 0x10F3 (twincat_read_coe_dictionary, indexFilter '10F3'), and the slave must be at least in PREOP.");
        int maximum = max.Data[0];

        int newest = ReadByte(2, errors) ?? 0;
        int newestAck = ReadByte(3, errors) ?? 0;
        int? available = ReadByte(4, errors);
        var flags = coe.Read(EtherCatDeviceDetailReader.CoeGroup, Offset(5), 8);
        string? flagsHex = null;
        if (flags.Ok && flags.Data.Length >= 2) flagsHex = $"0x{BinaryPrimitives.ReadUInt16LittleEndian(flags.Data):X4}";
        else if (flags.Ok && flags.Data.Length == 1) flagsHex = $"0x{flags.Data[0]:X4}";
        else if (!flags.Ok) errors.Add(new DiagHistoryReadError(5, flags.AdsError, flags.AdsErrorName));

        var messages = new List<DiagHistoryMessage>();
        int read = 0;
        int last = FirstMessageSubIndex + maximum - 1;
        if (maximum > 0 && newest >= FirstMessageSubIndex && newest <= last)
        {
            int wanted = limit is > 0 ? Math.Min(limit.Value, maximum) : maximum;
            bool acknowledged = false;
            int sub = newest;
            for (int i = 0; i < maximum && messages.Count < wanted; i++)
            {
                if (sub == newestAck) acknowledged = true;
                var r = coe.Read(EtherCatDeviceDetailReader.CoeGroup, Offset(sub), MessageReadLength);
                read++;
                if (!r.Ok) errors.Add(new DiagHistoryReadError(sub, r.AdsError, r.AdsErrorName));
                else if (!DiagMessageDecoder.IsEmpty(r.Data))
                    messages.Add(DiagMessageDecoder.Decode(sub, r.Data, texts, newestAck == 0 ? null : acknowledged));
                sub = sub == FirstMessageSubIndex ? last : sub - 1;
            }
        }

        return new DiagHistoryReadout(maximum, newest, newestAck, available is null ? null : available != 0, flagsHex,
            read, messages, errors);
    }

    private int? ReadByte(int subIndex, List<DiagHistoryReadError> errors)
    {
        var r = coe.Read(EtherCatDeviceDetailReader.CoeGroup, Offset(subIndex), 8);
        if (r.Ok && r.Data.Length >= 1) return r.Data[0];
        if (!r.Ok) errors.Add(new DiagHistoryReadError(subIndex, r.AdsError, r.AdsErrorName));
        return null;
    }
}

/// <summary>
/// Decodes one ETG.1020 diagnosis message: diag code (UDINT), flags (UINT: bits 0-3 type 0 info / 1 warning / 2 error,
/// bit 4 local time stamp, bits 8-15 number of parameters), text ID (UINT), time stamp (ULINT, ns; system time since
/// 2000-01-01 unless bit 4), then the parameters, each behind a UINT: bits 12-15 kind (0 data type in bits 0-11,
/// 1 byte array, 2 ASCII string, 3 Unicode string with the length in bits 0-11, 4 text ID), followed by the data.
/// </summary>
internal static class DiagMessageDecoder
{
    private const int HeaderLength = 16;
    private static readonly DateTime DcEpoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static bool IsEmpty(byte[] data) => data.Length < HeaderLength || data.AsSpan(0, HeaderLength).IndexOfAnyExcept((byte)0) < 0;

    public static DiagHistoryMessage Decode(int subIndex, byte[] data, IReadOnlyDictionary<int, string> texts, bool? acknowledged)
    {
        string hex = Convert.ToHexString(data);
        if (data.Length < HeaderLength)
            return new DiagHistoryMessage(subIndex, "unknown", "", "", null, null, 0, null, false, acknowledged, [], hex,
                $"Message is {data.Length} bytes; an ETG.1020 message has at least {HeaderLength}.");

        uint diagCode = BinaryPrimitives.ReadUInt32LittleEndian(data);
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        ushort textId = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
        ulong timestamp = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(8));
        bool local = (flags & 0x10) != 0;
        int paramCount = flags >> 8;
        string type = (flags & 0xF) switch { 0 => "info", 1 => "warning", 2 => "error", var other => $"type{other}" };

        var parameters = new List<DiagHistoryParameter>();
        var notes = new List<string>();
        int pos = HeaderLength;
        for (int i = 0; i < paramCount; i++)
        {
            if (pos + 2 > data.Length) { notes.Add($"Parameter {i + 1} of {paramCount} is missing."); break; }
            ushort pflags = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
            pos += 2;
            int kind = pflags >> 12;
            int arg = pflags & 0xFFF;
            DiagHistoryParameter? p = kind switch
            {
                0 => DataTypeParameter(data, ref pos, arg),
                1 => Bytes(data, ref pos, arg, "byteArray", b => Convert.ToHexString(b)),
                2 => Bytes(data, ref pos, arg, "ascii", b => Encoding.ASCII.GetString(b).TrimEnd('\0')),
                3 => Bytes(data, ref pos, arg, "unicode", b => Encoding.Unicode.GetString(b).TrimEnd('\0')),
                4 => TextIdParameter(data, ref pos, texts),
                _ => null,
            };
            if (p is null)
            {
                notes.Add($"Parameter {i + 1} has unknown or truncated kind/type 0x{pflags:X4}; the rest is not decoded.");
                break;
            }
            parameters.Add(p);
        }

        string? template = texts.TryGetValue(textId, out var t) ? t : null;
        string? text = template is null ? null : DiagTextFormatter.Format(template, parameters, texts);
        if (template is null) notes.Add($"Text ID 0x{textId:X4} is not in the ESI.");

        string? time = null;
        if (!local && timestamp > 0)
        {
            long ticks = (long)Math.Min(timestamp / 100, (ulong)(DateTime.MaxValue - DcEpoch).Ticks);
            time = DcEpoch.AddTicks(ticks).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        }

        return new DiagHistoryMessage(subIndex, type, $"0x{diagCode:X8}", $"0x{textId:X4}", text, template, timestamp,
            time, local, acknowledged, parameters, hex, notes.Count == 0 ? null : string.Join(" ", notes));
    }

    private static DiagHistoryParameter? Bytes(byte[] data, ref int pos, int length, string kind, Func<byte[], object> value)
    {
        if (pos + length > data.Length) return null;
        byte[] b = data.AsSpan(pos, length).ToArray();
        pos += length;
        return new DiagHistoryParameter(kind, null, value(b), Convert.ToHexString(b));
    }

    private static DiagHistoryParameter? TextIdParameter(byte[] data, ref int pos, IReadOnlyDictionary<int, string> texts)
    {
        if (pos + 2 > data.Length) return null;
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
        string hex = Convert.ToHexString(data.AsSpan(pos, 2));
        pos += 2;
        return new DiagHistoryParameter("textId", null, texts.TryGetValue(id, out var t) ? t : $"0x{id:X4}", hex);
    }

    // ETG data type indexes (CoE object dictionary, ETG.1000.6).
    private static DiagHistoryParameter? DataTypeParameter(byte[] data, ref int pos, int dataType)
    {
        (string name, int size) = dataType switch
        {
            0x01 => ("BOOL", 1),
            0x02 => ("SINT", 1),
            0x03 => ("INT", 2),
            0x04 => ("DINT", 4),
            0x05 => ("USINT", 1),
            0x06 => ("UINT", 2),
            0x07 => ("UDINT", 4),
            0x08 => ("REAL", 4),
            0x11 => ("LREAL", 8),
            0x15 => ("LINT", 8),
            0x1B => ("ULINT", 8),
            _ => ("", 0),
        };
        if (size == 0 || pos + size > data.Length) return null;
        var s = data.AsSpan(pos, size);
        object value = dataType switch
        {
            0x01 => s[0] != 0,
            0x02 => (long)(sbyte)s[0],
            0x03 => (long)BinaryPrimitives.ReadInt16LittleEndian(s),
            0x04 => (long)BinaryPrimitives.ReadInt32LittleEndian(s),
            0x05 => (ulong)s[0],
            0x06 => (ulong)BinaryPrimitives.ReadUInt16LittleEndian(s),
            0x07 => (ulong)BinaryPrimitives.ReadUInt32LittleEndian(s),
            0x08 => (double)BinaryPrimitives.ReadSingleLittleEndian(s),
            0x11 => BinaryPrimitives.ReadDoubleLittleEndian(s),
            0x15 => BinaryPrimitives.ReadInt64LittleEndian(s),
            _ => BinaryPrimitives.ReadUInt64LittleEndian(s),
        };
        string hex = Convert.ToHexString(s);
        pos += size;
        return new DiagHistoryParameter("dataType", name, value, hex);
    }
}

/// <summary>
/// Fills the printf placeholders of an ESI message text (%d %i %u %x %X %s %c %f, with flags, width and the h/l
/// length modifiers) with the message parameters in order. %x without a width is padded to the parameter's size, as the
/// XAE shows it ("Module:0x0005" for a UINT). A placeholder without a parameter stays as it is.
/// </summary>
internal static partial class DiagTextFormatter
{
    [GeneratedRegex(@"%(?<flags>[-+ 0#]*)(?<width>\d*)(?:\.(?<prec>\d+))?(?:hh|h|ll|l|L)?(?<conv>[diuxXscfgeE%])")]
    private static partial Regex Placeholder();

    public static string Format(string template, IReadOnlyList<DiagHistoryParameter> parameters, IReadOnlyDictionary<int, string> texts)
    {
        int next = 0;
        return Placeholder().Replace(template, m =>
        {
            char conv = m.Groups["conv"].Value[0];
            if (conv == '%') return "%";
            if (next >= parameters.Count) return m.Value;
            var p = parameters[next++];
            return FormatOne(p, conv, m.Groups["flags"].Value, m.Groups["width"].Value, m.Groups["prec"].Value) ?? m.Value;
        });
    }

    private static string? FormatOne(DiagHistoryParameter p, char conv, string flags, string widthText, string precText)
    {
        int width = int.TryParse(widthText, NumberStyles.None, CultureInfo.InvariantCulture, out int w) ? w : 0;
        bool zero = flags.Contains('0') && !flags.Contains('-');
        string body;
        switch (conv)
        {
            case 'x' or 'X':
                ulong? raw = RawUnsigned(p);
                if (raw is null) return Text(p);
                int pad = width > 0 && zero ? width : width == 0 ? SizeOf(p) * 2 : 0;
                body = raw.Value.ToString(conv == 'x' ? "x" : "X", CultureInfo.InvariantCulture).PadLeft(pad, '0');
                break;
            case 'd' or 'i':
                body = p.Value switch
                {
                    long l => l.ToString(CultureInfo.InvariantCulture),
                    ulong u => SignedOf(p, u).ToString(CultureInfo.InvariantCulture),
                    bool b => b ? "1" : "0",
                    _ => Text(p),
                };
                break;
            case 'u':
                ulong? un = RawUnsigned(p);
                body = un?.ToString(CultureInfo.InvariantCulture) ?? Text(p);
                break;
            case 'f' or 'g' or 'e' or 'E':
                int prec = int.TryParse(precText, NumberStyles.None, CultureInfo.InvariantCulture, out int pr) ? pr : 6;
                body = p.Value switch
                {
                    double d => d.ToString(conv == 'f' ? $"F{prec}" : "G", CultureInfo.InvariantCulture),
                    long l => l.ToString(CultureInfo.InvariantCulture),
                    ulong u => u.ToString(CultureInfo.InvariantCulture),
                    _ => Text(p),
                };
                break;
            case 'c':
                body = p.Value is ulong c and < 128 ? ((char)c).ToString() : Text(p);
                break;
            default:
                body = Text(p);
                break;
        }
        if (width > body.Length)
            body = flags.Contains('-') ? body.PadRight(width) : body.PadLeft(width, zero && conv is not ('s' or 'c') ? '0' : ' ');
        return body;
    }

    private static string Text(DiagHistoryParameter p) => p.Value switch
    {
        null => p.Hex,
        bool b => b ? "TRUE" : "FALSE",
        double d => d.ToString("G", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var o => o.ToString() ?? p.Hex,
    };

    private static int SizeOf(DiagHistoryParameter p) => p.Kind == "dataType" ? p.Hex.Length / 2 : 0;

    // The parameter's bytes as an unsigned number (two's complement for signed types), for %x and %u.
    private static ulong? RawUnsigned(DiagHistoryParameter p)
    {
        if (p.Kind is not ("dataType" or "byteArray") || p.Hex.Length is 0 or > 16) return null;
        byte[] b = Convert.FromHexString(p.Hex);
        ulong v = 0;
        for (int i = b.Length - 1; i >= 0; i--) v = (v << 8) | b[i];
        return v;
    }

    private static long SignedOf(DiagHistoryParameter p, ulong u) => SizeOf(p) switch
    {
        1 => (sbyte)u,
        2 => (short)u,
        4 => (int)u,
        _ => (long)u,
    };
}

/// <summary>Message texts by text ID from the ESI device's <c>Profile/DiagMessages</c> (English, LcId 1033, preferred).</summary>
internal static class EsiDiagTexts
{
    /// <summary>
    /// The message texts of the slave from its ESI file, and a note when they are missing or from a fallback revision.
    /// A missing or unreadable ESI only costs the texts. An ESI whose dictionary lacks 0x10F3 means the slave type has no
    /// diagnosis history (most simple terminals): that throws, so the call is refused before any ADS read.
    /// </summary>
    public static (IReadOnlyDictionary<int, string> Texts, string? Note) Load(
        string? esiPath, long productCode, long revisionNo, string slaveType)
    {
        var none = new Dictionary<int, string>();
        if (esiPath is null)
            return (none, $"ESI file for '{slaveType}' not found: messages without text.");

        var doc = new XmlDocument();
        try
        {
            using var reader = XmlReader.Create(esiPath);
            doc.Load(reader);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return (none, $"ESI file '{esiPath}' could not be read ({ex.Message}): messages without text.");
        }

        var (device, fallback) = EsiDictionaryParser.FindDevice(doc, productCode, revisionNo);
        if (device is null)
            return (none, $"'{slaveType}' (ProductCode={productCode:X8}) not found in ESI '{esiPath}': messages without text.");
        if (HasDiagHistory(device) == false)
            throw new InvalidOperationException(
                $"'{slaveType}' has no Diagnosis History: its ESI dictionary has no object 0x10F3. Only some terminals " +
                "have one, mostly TwinSAFE and complex terminals.");
        return (Parse(device), fallback);
    }

    public static IReadOnlyDictionary<int, string> Parse(XmlNode device)
    {
        var texts = new Dictionary<int, string>();
        var nodes = device.SelectNodes("Profile/DiagMessages/DiagMessage");
        if (nodes is null || nodes.Count == 0) nodes = device.SelectNodes("DiagMessages/DiagMessage");
        if (nodes is null) return texts;
        foreach (XmlNode node in nodes)
        {
            string idText = node["TextId"]?.InnerText?.Trim() ?? "";
            if (!TryParseId(idText, out int id)) continue;
            XmlNode? chosen = null;
            var messageTexts = node.SelectNodes("MessageText");
            if (messageTexts is null) continue;
            foreach (XmlNode m in messageTexts)
            {
                chosen ??= m;
                if (m.Attributes?["LcId"]?.Value == "1033") { chosen = m; break; }
            }
            string? text = chosen?.InnerText?.Trim();
            if (!string.IsNullOrEmpty(text)) texts.TryAdd(id, text);
        }
        return texts;
    }

    /// <summary>
    /// Whether the ESI device's offline dictionary has the Diagnosis History object 0x10F3; null when the device has no
    /// dictionary in the ESI (then only the slave can tell).
    /// </summary>
    public static bool? HasDiagHistory(XmlNode device)
    {
        var indexes = device.SelectNodes("Profile/Dictionary/Objects/Object/Index");
        if (indexes is null || indexes.Count == 0) return null;
        foreach (XmlNode index in indexes)
            if (TryParseId(index.InnerText.Trim(), out int value) && value == DiagHistoryReader.Index) return true;
        return false;
    }

    private static bool TryParseId(string s, out int id)
    {
        if (s.StartsWith("#x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
    }
}
