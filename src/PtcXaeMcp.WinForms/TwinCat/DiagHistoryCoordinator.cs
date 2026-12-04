using System.Text.Json;
using System.Text.Json.Serialization;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// twincat_read_diag_history: validates the arguments and shapes the result as a summary line, the messages as the XAE's
/// Diag History tab lists them, and JSON. Bad arguments, an unreachable slave and a slave without 0x10F3 are "[Error]".
/// </summary>
internal sealed class DiagHistoryCoordinator(ITwinCatSession session)
{
    internal const int MaxLimit = 255;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Read(string? treePath, int? limit, int? timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(treePath))
            return "[Error] treePath is required (the EtherCAT box, e.g. a TwinSAFE terminal).";
        string path = treePath.Trim();
        if (path.Equals("TIID", StringComparison.OrdinalIgnoreCase))
            return "[Error] treePath must be an EtherCAT box under TIID (not the root).";
        if (limit is < 0 or > MaxLimit)
            return $"[Error] limit {limit} is out of range (1-{MaxLimit}; 0 or omitted = all messages).";

        string? timeoutError = AdsTimeout.Resolve(timeoutMs, out int timeout);
        if (timeoutError is not null) return timeoutError;

        string? guard = SessionGuards.RequireOpenSolution(session);
        if (guard is not null) return guard;

        DiagHistoryResult result;
        try { result = session.ReadDiagHistory(path, limit is 0 ? null : limit, timeout); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return McpErrors.EnsureError(ex.Message);
        }

        return Summary(result) + Environment.NewLine + Lines(result) + JsonSerializer.Serialize(result, JsonOpts);
    }

    internal static string Summary(DiagHistoryResult r)
    {
        int errors = r.Messages.Count(m => m.Type == "error");
        int warnings = r.Messages.Count(m => m.Type == "warning");
        string unack = r.Messages.Any(m => m.Acknowledged == false)
            ? $", {r.Messages.Count(m => m.Acknowledged == false)} not acknowledged" : "";
        string readErrors = r.Errors.Count > 0 ? $", {r.Errors.Count} read errors" : "";
        string esi = r.EsiNote is not null ? $" [{r.EsiNote}]" : "";
        // The first fault is the oldest error that was read (the list is newest first; the ring buffer may have dropped older ones).
        var oldestError = r.Messages.LastOrDefault(m => m.Type == "error");
        string first = oldestError is null ? ""
            : $" Oldest error read: ({oldestError.TextId}) {oldestError.Text ?? oldestError.Hex}{(oldestError.Time is null ? "" : $" at {oldestError.Time}")}.";
        return $"{r.SlaveType} at {r.NetId}:{r.Port}: {r.Messages.Count} diagnosis messages (newest first; {errors} errors, " +
               $"{warnings} warnings{unack}{readErrors}), ring buffer of {r.MaximumMessages}.{first}{esi}";
    }

    // One line per message, as the XAE shows it: time, type, "(0xTEXTID) text".
    internal static string Lines(DiagHistoryResult r)
    {
        if (r.Messages.Count == 0) return string.Empty;
        var sb = new System.Text.StringBuilder();
        foreach (var m in r.Messages)
        {
            string when = m.Time ?? (m.LocalTime ? $"local {m.TimestampNs} ns" : "-");
            sb.Append(when).Append("  ").Append(m.Type).Append("  (").Append(m.TextId).Append(") ")
              .Append(m.Text ?? m.Note ?? m.Hex).AppendLine();
        }
        return sb.ToString();
    }
}
