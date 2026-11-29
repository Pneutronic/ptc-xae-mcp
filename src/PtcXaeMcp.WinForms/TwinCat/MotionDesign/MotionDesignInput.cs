namespace PtcXaeMcp.WinForms.TwinCat.MotionDesign;

/// <summary>The load case the Motion Designer project gets: belt (conveyor belt load case), spindle, rotary (general load case).</summary>
internal enum MotionMechanism { Belt, Spindle, Rotary }

/// <summary>Ball screw or trapezoid spindle (selects the Motion Designer efficiency/friction presets).</summary>
internal enum SpindleType { Ball, Trapezoid }

/// <summary>The drive family of the DC link: EL72x1 (48 V DC), AX5000 or AX8000 (400 V 3-phase).</summary>
internal enum DriveFamily { EL72, AX5000, AX8000 }

/// <summary>
/// The values written into one Motion Designer axis. The tool does no sizing and no selection: every value comes from
/// the caller. Lengths in mm, masses in kg, times in s, angles in degrees, inertia in kg·m², forces in N, torques in N·m.
/// </summary>
internal sealed record MotionDesignInput
{
    public MotionMechanism? Mechanism { get; init; }
    /// <summary>Linear axes: true = vertical (inclination 90°), false = horizontal.</summary>
    public bool Vertical { get; init; }
    public double? MassKg { get; init; }
    public double? StrokeMm { get; init; }
    public double? AngleDeg { get; init; }
    public double? MoveTimeS { get; init; }
    public double? DwellTimeS { get; init; }
    public double? CycleTimeS { get; init; }
    public double? PulleyDiameterMm { get; init; }
    public double? LeadMm { get; init; }
    public SpindleType? SpindleType { get; init; }
    public double? SpindleInertiaKgm2 { get; init; }
    /// <summary>Rotary: inertia of the turning parts at the load side.</summary>
    public double? InertiaKgm2 { get; init; }
    public double? GearRatio { get; init; }
    public double? ExternalForceN { get; init; }
    public double? LoadTorqueNm { get; init; }
    public double? FrictionCoefficient { get; init; }
    /// <summary>Acceleration (= deceleration) time as a fraction of the move time.</summary>
    public double? AccelFraction { get; init; }
    /// <summary>Jerk time as a fraction of the acceleration time.</summary>
    public double? JerkFraction { get; init; }
    public DriveFamily? DriveFamily { get; init; }
    public string? MotorOrderCode { get; init; }
    public bool MotorBrake { get; init; }
    public string? DriveOrderCode { get; init; }
    /// <summary>Accessories plugged into the drive (e.g. AX5805-0000), written as child elements of the drive.</summary>
    public IReadOnlyList<string> DriveAccessories { get; init; } = [];
    /// <summary>Modules of the DC link besides the axis modules (e.g. the AX8000 power supply AX8620-0000-0000).</summary>
    public IReadOnlyList<string> AdditionalModules { get; init; } = [];
    public string? AxisName { get; init; }
    public string? ProjectName { get; init; }

    /// <summary>A Beckhoff order code as the database writes it: upper case, placeholders lower case ("AX5106-0000-02xx", "AX8108-0x00-0000").</summary>
    public static string NormalizeOrderCode(string code)
    {
        string upper = code.Trim().ToUpperInvariant();
        return upper.Length <= 2 ? upper : upper[..2] + upper[2..].Replace('X', 'x');
    }

    /// <summary>The drive family a drive order code belongs to (EL72xx, AX5xxx, AX8xxx), or null.</summary>
    public static DriveFamily? FamilyOf(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        string c = code.Trim().ToUpperInvariant();
        if (c.StartsWith("EL72", StringComparison.Ordinal)) return MotionDesign.DriveFamily.EL72;
        if (c.StartsWith("AX5", StringComparison.Ordinal)) return MotionDesign.DriveFamily.AX5000;
        if (c.StartsWith("AX8", StringComparison.Ordinal)) return MotionDesign.DriveFamily.AX8000;
        return null;
    }

    /// <summary>The dwell after each move: as given, else half of what the cycle leaves after two moves.</summary>
    public double Dwell => DwellTimeS ?? Math.Max(0, ((CycleTimeS ?? 2 * (MoveTimeS ?? 0)) - 2 * (MoveTimeS ?? 0)) / 2);
}
