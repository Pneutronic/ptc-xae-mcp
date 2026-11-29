using PtcXaeMcp.WinForms.Security;
using PtcXaeMcp.WinForms.TwinCat.MotionDesign;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace PtcXaeMcp.WinForms;

internal sealed partial class TwinCatMcpTools
{
    // TwinCAT Motion Designer (TE5910) projects on disk — file-only, no XAE and no open solution (allow-listed in
    // McpToolResultContractTests). The tools write and read; sizing and product selection are the caller's.

    [McpServerTool(Name = "twincat_motion_design_create", ReadOnly = false, Destructive = false)]
    [Description("Write a TwinCAT Motion Designer project (.tnzip) for one servo axis. " +
                 "Writes the given values only, no sizing and no product selection: pass the load, the motion, the motor, the drive and its accessories. " +
                 "Writes the DC link (EL72 48 V DC, AX5000 or AX8000 400 V) with the given extra modules, the load case (belt = conveyor " +
                 "belt, spindle, rotary = general load case with the given inertia), the profile move out, dwell, move back, dwell, " +
                 "a gearbox transmission when gearRatio > 1, and a constant process force. Missing values are refused with their names. " +
                 "Open the file in the XAE via File > Open > Open Solution from Archive. An existing file is refused unless overwrite=true. " +
                 "targetPath must lie in an allowed directory (%TEMP%, %LOCALAPPDATA%\\ptc-xae-mcp, the TwinCAT installation or " +
                 "PTC_XAE_MCP_ALLOWED_PATHS).")]
    public string MotionDesignCreate(
        [Description("Output file, must end in .tnzip.")] string targetPath,
        [Description("belt | spindle | rotary.")] string mechanism,
        [Description("Time for one move in s.")] double moveTimeS,
        [Description("EL72 | AX5000 | AX8000 (may be left empty when drive is given).")] string? driveFamily = null,
        [Description("Linear axes: true = vertical (90°), false = horizontal. Default false.")] bool vertical = false,
        [Description("Belt/spindle: moving mass in kg.")] double? massKg = null,
        [Description("Belt/spindle: travel per move in mm.")] double? strokeMm = null,
        [Description("Rotary: rotation per move in degrees.")] double? angleDeg = null,
        [Description("Dwell after each move in s (alternative to cycleTimeS).")] double? dwellTimeS = null,
        [Description("Cycle time in s (out + dwell + back + dwell).")] double? cycleTimeS = null,
        [Description("Belt: pitch diameter of the drive pulley in mm.")] double? pulleyDiameterMm = null,
        [Description("Spindle: lead in mm per revolution.")] double? leadMm = null,
        [Description("Spindle: ball | trapezoid (Motion Designer efficiency and friction presets). Default ball.")] string? spindleType = null,
        [Description("Spindle: inertia of the spindle in kg·m². Default 0.")] double? spindleInertiaKgm2 = null,
        [Description("Rotary: inertia of the turning parts in kg·m².")] double? inertiaKgm2 = null,
        [Description("Gearbox ratio i (motor turns per output turn). Default 1 = no gearbox.")] double? gearRatio = null,
        [Description("Linear: constant process force in N.")] double? externalForceN = null,
        [Description("Rotary: constant process torque in N·m.")] double? loadTorqueNm = null,
        [Description("Friction coefficient μ; empty = Motion Designer preset for the mechanism.")] double? frictionCoefficient = null,
        [Description("Acceleration time as a fraction of the move time, above 0 up to 0.5. Default 0.333.")] double? accelFraction = null,
        [Description("Jerk time as a fraction of the acceleration time, 0 to 1. Default 0.2.")] double? jerkFraction = null,
        [Description("Motor order code, e.g. AM8043-0KH1-0000. Empty = no motor (the Motion Designer proposes one).")] string? motor = null,
        [Description("Motor with holding brake. Default false.")] bool motorBrake = false,
        [Description("Drive order code, e.g. EL7211, AX5106-0000-02xx, AX8108-0x00-0000. Empty = no drive.")] string? drive = null,
        [Description("Accessories plugged into the drive, comma-separated, e.g. AX5805-0000.")] string? driveAccessories = null,
        [Description("Further DC link modules, comma-separated, e.g. AX8620-0000-0000.")] string? additionalModules = null,
        [Description("Project name (default 'Motion Design').")] string? projectName = null,
        [Description("Axis name (default from the mechanism).")] string? axisName = null,
        [Description("Replace an existing file. Default false.")] bool overwrite = false,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_motion_design_create",
            new { targetPath, mechanism, moveTimeS, driveFamily, vertical, massKg, strokeMm, angleDeg, dwellTimeS, cycleTimeS,
                  pulleyDiameterMm, leadMm, spindleType, spindleInertiaKgm2, inertiaKgm2, gearRatio, externalForceN, loadTorqueNm,
                  frictionCoefficient, accelFraction, jerkFraction, motor, motorBrake, drive, driveAccessories, additionalModules,
                  projectName, axisName, overwrite }, () =>
            {
                if (McpPathGuard.CheckRequiredFile(targetPath, solutionDirectory: null, "targetPath") is { } pathError) return pathError;
                if (!Enum.TryParse(mechanism?.Trim(), ignoreCase: true, out MotionMechanism mech))
                    return $"[Error] mechanism '{mechanism}' is unknown. Use belt, spindle or rotary.";
                SpindleType? spindle = null;
                if (!string.IsNullOrWhiteSpace(spindleType))
                {
                    if (!Enum.TryParse(spindleType.Trim(), ignoreCase: true, out SpindleType s))
                        return $"[Error] spindleType '{spindleType}' is unknown. Use ball or trapezoid.";
                    spindle = s;
                }
                DriveFamily? family = null;
                if (!string.IsNullOrWhiteSpace(driveFamily))
                {
                    family = MotionDesignInput.FamilyOf(driveFamily);
                    if (family is null) return $"[Error] driveFamily '{driveFamily}' is unknown. Use EL72, AX5000 or AX8000.";
                }
                var input = new MotionDesignInput
                {
                    Mechanism = mech, Vertical = vertical, MassKg = massKg, StrokeMm = strokeMm, AngleDeg = angleDeg, MoveTimeS = moveTimeS,
                    DwellTimeS = dwellTimeS, CycleTimeS = cycleTimeS, PulleyDiameterMm = pulleyDiameterMm, LeadMm = leadMm,
                    SpindleType = spindle, SpindleInertiaKgm2 = spindleInertiaKgm2, InertiaKgm2 = inertiaKgm2, GearRatio = gearRatio,
                    ExternalForceN = externalForceN, LoadTorqueNm = loadTorqueNm, FrictionCoefficient = frictionCoefficient,
                    AccelFraction = accelFraction, JerkFraction = jerkFraction, DriveFamily = family,
                    MotorOrderCode = string.IsNullOrWhiteSpace(motor) ? null : motor.Trim().ToUpperInvariant(), MotorBrake = motorBrake,
                    DriveOrderCode = string.IsNullOrWhiteSpace(drive) ? null : MotionDesignInput.NormalizeOrderCode(drive),
                    DriveAccessories = SplitList(driveAccessories), AdditionalModules = SplitList(additionalModules),
                    ProjectName = projectName, AxisName = axisName,
                };
                return new MotionDesignCoordinator().Create(input, targetPath, overwrite);
            }, cancellationToken);

    [McpServerTool(Name = "twincat_motion_design_read", ReadOnly = true)]
    [Description("Summarise a TwinCAT Motion Designer project without the XAE. " +
                 "Reads a .tnzip archive, a .tcmdproj or its config.xml. Per DC link the drive group, supply and extra modules; per axis " +
                 "the load case and its values, the motion sections, process force/mass sections, drive, motor (brake), gearbox, " +
                 "transmissions, overall ratio and feed constant. Contact data of the project is not returned. path must lie in an " +
                 "allowed directory (%TEMP%, %LOCALAPPDATA%\\ptc-xae-mcp, the TwinCAT installation or PTC_XAE_MCP_ALLOWED_PATHS). " +
                 "Result: a summary line, then JSON.")]
    public string MotionDesignRead(
        [Description("Path of the .tnzip, .tcmdproj or config.xml.")] string path,
        CancellationToken cancellationToken = default)
        => bridge.Activity.Trace("twincat_motion_design_read", new { path }, () =>
            McpPathGuard.CheckRequiredFile(path, solutionDirectory: null, "path")
            ?? new MotionDesignCoordinator().Read(path), cancellationToken);

    private static List<string> SplitList(string? list) =>
        string.IsNullOrWhiteSpace(list) ? [] : list.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).ToList();
}
