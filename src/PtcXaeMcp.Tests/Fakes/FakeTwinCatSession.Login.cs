using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests.Fakes;

internal sealed partial class FakeTwinCatSession
{
    // ---- plc-login ----
    public LoginPlcResult FakeLoginPlcResult { get; set; } =
        new LoginPlcResult(true, "OnlineChange", "none", true, "running", "PLC logged in (fake).");
    public Exception? LoginPlcThrows { get; set; }

    public LoginPlcResult LoginPlc(LoginMode mode, bool allowDownloadFallback = false, string? plcProjectName = null, bool updateBootProject = true)
    {
        CallLog.Add(plcProjectName is null && updateBootProject
            ? $"LoginPlc({mode}, downloadFallback={allowDownloadFallback})"
            : $"LoginPlc({mode}, downloadFallback={allowDownloadFallback}, plc={plcProjectName}, boot={updateBootProject})");
        if (LoginPlcThrows is not null) throw LoginPlcThrows;
        return FakeLoginPlcResult;
    }

    public Dictionary<string, PlcProjectIdentity> PlcProjectIdentities { get; } = new(StringComparer.OrdinalIgnoreCase);
    public PlcProjectIdentity ResolvePlcProject(string plcProjectName)
    {
        CallLog.Add($"ResolvePlcProject({plcProjectName})");
        return PlcProjectIdentities.TryGetValue(plcProjectName, out var p)
            ? p : throw new InvalidOperationException($"PLC project '{plcProjectName}' not found under TIPC.");
    }

    public Dictionary<string, bool> BootAutostart { get; } = new(StringComparer.OrdinalIgnoreCase);
    public PlcBootAutostartResult PlcBootAutostart(string? plcProjectName, bool? enable)
    {
        string plc = plcProjectName ?? "PLC";
        CallLog.Add($"PlcBootAutostart({plc},{enable})");
        bool? before = BootAutostart.TryGetValue(plc, out bool b) ? b : null;
        if (enable is { } e) BootAutostart[plc] = e;
        bool? after = BootAutostart.TryGetValue(plc, out bool a) ? a : null;
        return new PlcBootAutostartResult(plc, 851, before, after, before != after, "fake");
    }
}
