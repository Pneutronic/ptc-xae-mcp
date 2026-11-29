using System.Text.Json;
using System.Text.Json.Serialization;

namespace PtcXaeMcp.WinForms.TwinCat.MotionDesign;

/// <summary>
/// Writes and reads Motion Designer projects. File-only — no XAE and no COM session. The tool writes what it is given;
/// sizing, product selection and questions to the user are the caller's job.
/// </summary>
internal sealed class MotionDesignCoordinator
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal MotionProjectWriter Writer { get; init; } = new();

    public string Create(MotionDesignInput input, string targetPath, bool overwrite)
    {
        if (!string.Equals(Path.GetExtension(targetPath), ".tnzip", StringComparison.OrdinalIgnoreCase))
            return "[Error] targetPath must end in .tnzip (the XAE opens it through File > Open > Open Solution from Archive).";
        if (File.Exists(targetPath) && !overwrite)
            return $"[Error] {targetPath} already exists. Pass overwrite=true to replace it.";
        if (Validate(input) is { } invalid) return invalid;

        var files = Writer.Build(input);
        try
        {
            MotionProjectWriter.WriteArchive(files, targetPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"[Error] Cannot write {targetPath}: {ex.Message}";
        }

        string axis = string.IsNullOrWhiteSpace(input.AxisName) ? MotionProjectWriter.DefaultAxisName(input) : input.AxisName.Trim();
        return $"Written {targetPath}: project '{files.Name}', axis '{axis}', motor {input.MotorOrderCode ?? "-"}, drive {input.DriveOrderCode ?? "-"}" +
               (input.DriveAccessories.Count > 0 ? $", drive accessories {string.Join(", ", input.DriveAccessories)}" : "") +
               (input.AdditionalModules.Count > 0 ? $", DC link modules {string.Join(", ", input.AdditionalModules)}" : "") + ".\n" +
               "Next: open it in the XAE (File > Open > Open Solution from Archive) and check the Motion Designer's result pages.";
    }

    public string Read(string path)
    {
        var (summary, error) = MotionProjectReader.Read(path);
        if (error is not null) return error;
        var s = summary!;
        int axes = s.DcLinks.Sum(d => d.Axes.Count);
        return $"Motion Designer project '{s.ProjectName}' (format {s.Version}): {s.DcLinks.Count} DC link(s), {axes} axis/axes.\n" +
               JsonSerializer.Serialize(s, JsonOpts);
    }

    /// <summary>Missing or impossible values, as one [Error] text; null when the project can be written.</summary>
    internal static string? Validate(MotionDesignInput i)
    {
        var missing = new List<string>();
        if (i.Mechanism is null) missing.Add("mechanism");
        if (i.MoveTimeS is null) missing.Add("moveTimeS");
        if (i.DriveFamily is null && MotionDesignInput.FamilyOf(i.DriveOrderCode) is null) missing.Add("driveFamily (or drive)");
        switch (i.Mechanism)
        {
            case MotionMechanism.Belt:
                if (i.MassKg is null) missing.Add("massKg");
                if (i.StrokeMm is null) missing.Add("strokeMm");
                if (i.PulleyDiameterMm is null) missing.Add("pulleyDiameterMm");
                break;
            case MotionMechanism.Spindle:
                if (i.MassKg is null) missing.Add("massKg");
                if (i.StrokeMm is null) missing.Add("strokeMm");
                if (i.LeadMm is null) missing.Add("leadMm");
                break;
            case MotionMechanism.Rotary:
                if (i.InertiaKgm2 is null) missing.Add("inertiaKgm2");
                if (i.AngleDeg is null) missing.Add("angleDeg");
                break;
        }

        var bad = new List<string>();
        void Positive(string name, double? v) { if (v is <= 0 || v is double.NaN) bad.Add($"{name} must be > 0 (got {v})"); }
        void NotNegative(string name, double? v) { if (v is < 0) bad.Add($"{name} must not be negative (got {v})"); }
        Positive("massKg", i.MassKg); Positive("strokeMm", i.StrokeMm); Positive("angleDeg", i.AngleDeg);
        Positive("moveTimeS", i.MoveTimeS); Positive("cycleTimeS", i.CycleTimeS); Positive("pulleyDiameterMm", i.PulleyDiameterMm);
        Positive("leadMm", i.LeadMm); Positive("gearRatio", i.GearRatio); Positive("inertiaKgm2", i.InertiaKgm2);
        NotNegative("dwellTimeS", i.DwellTimeS); NotNegative("spindleInertiaKgm2", i.SpindleInertiaKgm2);
        NotNegative("externalForceN", i.ExternalForceN); NotNegative("frictionCoefficient", i.FrictionCoefficient);
        if (i.AccelFraction is <= 0 or > 0.5) bad.Add($"accelFraction must be in (0, 0.5] (got {i.AccelFraction})");
        if (i.JerkFraction is < 0 or > 1) bad.Add($"jerkFraction must be in [0, 1] (got {i.JerkFraction})");
        if (i.CycleTimeS is { } c && i.MoveTimeS is { } m && c < 2 * m)
            bad.Add($"cycleTimeS {c} is shorter than two moves of {m} s (out and back)");
        if (!string.IsNullOrWhiteSpace(i.DriveOrderCode) && i.DriveFamily is { } f && MotionDesignInput.FamilyOf(i.DriveOrderCode) is { } g && f != g)
            bad.Add($"drive {i.DriveOrderCode} is an {g} drive, but driveFamily is {f}");

        if (missing.Count == 0 && bad.Count == 0) return null;
        return "[Error] Not written." +
               (missing.Count > 0 ? " Missing: " + string.Join(", ", missing) + "." : "") +
               (bad.Count > 0 ? " Invalid: " + string.Join("; ", bad) + "." : "");
    }
}
