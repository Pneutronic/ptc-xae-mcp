using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat.MotionDesign;

/// <summary>The three files of a Motion Designer solution.</summary>
internal sealed record MotionProjectFiles(string Name, string Solution, string Project, string Config);

/// <summary>
/// Writes a TwinCAT Motion Designer project for one axis from given values: a TcXaeShell solution with a
/// <c>.tcmdproj</c> and its <c>config.xml</c>, zipped as <c>.tnzip</c> like the XAE's "Save as archive". The element
/// layout follows projects saved by Motion Designer 1.9 (format version 1.9.1.0); the optimiser and filter settings
/// are left out so the Motion Designer uses its defaults. No sizing and no product selection happen here.
/// </summary>
internal sealed class MotionProjectWriter
{
    public const string FormatVersion = "1.9.1.0";
    /// <summary>Project type GUID of a Motion Designer project inside a .sln.</summary>
    public const string ProjectTypeGuid = "{7D049A34-F7A8-47F4-AF65-57433FD83A7E}";
    /// <summary>Profile defaults when the caller gives none: accel = decel = 1/3 of the move, jerk over 20 % of it.</summary>
    public const double DefaultAccelFraction = 0.333, DefaultJerkFraction = 0.2;
    private const string ZeroGuid = "00000000-0000-0000-0000-000000000000";

    /// <summary>New GUIDs; tests replace it for stable output.</summary>
    internal Func<Guid> NewGuid { get; init; } = Guid.NewGuid;

    public MotionProjectFiles Build(MotionDesignInput input)
    {
        string projectName = SafeName(input.ProjectName, "Motion Design");
        string axisName = string.IsNullOrWhiteSpace(input.AxisName) ? DefaultAxisName(input) : input.AxisName.Trim();
        var family = input.DriveFamily ?? MotionDesignInput.FamilyOf(input.DriveOrderCode) ?? DriveFamily.AX5000;
        string projectGuid = NewGuid().ToString();
        string axisGuid = NewGuid().ToString();
        string driveCode = string.IsNullOrWhiteSpace(input.DriveOrderCode) ? "" : MotionDesignInput.NormalizeOrderCode(input.DriveOrderCode);
        var accessories = input.DriveAccessories.Where(a => !string.IsNullOrWhiteSpace(a)).Select(MotionDesignInput.NormalizeOrderCode).ToList();
        var modules = input.AdditionalModules.Where(a => !string.IsNullOrWhiteSpace(a)).Select(MotionDesignInput.NormalizeOrderCode).ToList();

        var dcLink = new XElement("TcMDDClink", new XAttribute("Version", FormatVersion),
            new XElement("GUID", NewGuid().ToString()),
            new XElement("Name", "DC link 1"),
            DcLinkProperties(family),
            new XElement("Axes", Axis(input, axisName, axisGuid, projectGuid, family, driveCode, accessories)),
            new XElement("AxisModules", driveCode.Length == 0 ? null : AxisModule(driveCode, family, axisName, axisGuid, accessories)),
            modules.Count == 0 ? null : new XElement("AdditionalModules",
                modules.Select(m => new XElement("AdditionalModule", new XElement("OrderCode", m), new XElement("UniqueOrderCode", m)))),
            new XElement("ReportExtension"));

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("TcMDProject", new XAttribute("Version", FormatVersion),
                new XElement("GUID", projectGuid),
                new XElement("ProjectName", projectName),
                new XElement("Description", projectName),
                new XElement("ResourceFiles"),
                new XElement("ReportExtension"),
                new XElement("DClinks", dcLink),
                PersonBlock("CustomerParam"),
                PersonBlock("UserParam")));

        string vsGuid = NewGuid().ToString("B").ToUpperInvariant();
        string solutionGuid = NewGuid().ToString("B").ToUpperInvariant();
        return new MotionProjectFiles(projectName, Solution(projectName, vsGuid, solutionGuid), ProjectFile(projectName, vsGuid), Serialize(doc));
    }

    /// <summary>Writes the solution as a .tnzip (zip with backslash paths, as the XAE writes it).</summary>
    public static void WriteArchive(MotionProjectFiles files, string targetPath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = targetPath + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            Add(zip, $"{files.Name}.sln", files.Solution);
            Add(zip, $"{files.Name}\\{files.Name}.tcmdproj", files.Project);
            Add(zip, $"{files.Name}\\config.xml", files.Config);
        }
        File.Move(temp, targetPath, overwrite: true);
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.Write(content);
    }

    internal static string DefaultAxisName(MotionDesignInput input) => input.Mechanism switch
    {
        MotionMechanism.Belt => input.Vertical ? "Lifting axis (belt)" : "Belt axis",
        MotionMechanism.Spindle => input.Vertical ? "Lifting axis (spindle)" : "Spindle axis",
        _ => "Rotary axis",
    };

    /// <summary>
    /// The Motion Designer stores a motor as UniqueOrderCode with feedback and brake digits 0 ("AM8043-0K00-0000") plus
    /// the options; the OrderCode is the configuration pattern ("AM8043-xKxx-0000"). Observed in saved projects.
    /// </summary>
    internal static (string Unique, string Generic) MotorCodes(string code)
    {
        string c = code.Trim().ToUpperInvariant();
        if (c.Length == 16 && c[6] == '-' && c[11] == '-')
            return (c[..7] + "0" + c[8] + "00" + c[11..], c[..7] + "x" + c[8] + "xx" + c[11..]);
        return (c, c);
    }

    private static XElement Axis(MotionDesignInput input, string axisName, string axisGuid, string projectGuid, DriveFamily family,
        string driveCode, IReadOnlyList<string> accessories)
    {
        bool rotary = input.Mechanism == MotionMechanism.Rotary;
        string posUnit = rotary ? "°" : "mm";
        double ratio = input.GearRatio is > 0 ? input.GearRatio.Value : 1;
        string ratioExpr = ratio == 1 ? "1" : $"1*({Num(ratio)}/1)";
        string feedPerRev = input.Mechanism switch
        {
            MotionMechanism.Belt => $"({Num((input.PulleyDiameterMm ?? 0) / 1000)}*1000*pi)",
            MotionMechanism.Spindle => $"({Num((input.LeadMm ?? 0) / 1000)}*1000)",
            _ => "(360)",
        };

        return new XElement("TcMDRotAxis", new XAttribute("Version", FormatVersion),
            new XElement("GUID", axisGuid),
            new XElement("Name", axisName),
            driveCode.Length == 0 ? null : DriveElement("Drive", driveCode, family, projectGuid, accessories),
            new XElement("ReportExtension"),
            new XElement("LoadcaseBlock", Loadcase(input, projectGuid)),
            Trajectory(input, projectGuid, posUnit),
            Block("ForceBlock", "ForceGenerator", projectGuid, ForceSections(input, projectGuid, rotary)),
            Block("MassBlock", "MassGenerator", projectGuid, []),
            string.IsNullOrWhiteSpace(input.MotorOrderCode) ? null : MotorElement(input.MotorOrderCode, projectGuid, input.MotorBrake),
            new XElement("MotorAccessories"),
            Utilization("MotorThermalUtilizationParameter", projectGuid),
            Utilization("DriveThermalUtilizationParameter", projectGuid),
            new XElement("EmergencyBrakeParameter",
                new XElement("Name", "EmergencyProperties"),
                new XElement("ProjectGUID", projectGuid),
                Number("EmergencyTorque", 0, "Nm")),
            new XElement("OverallGearRatio", ratioExpr),
            new XElement("Feedconstant", $"1/({ratioExpr})*{feedPerRev}"),
            new XElement("Transmissions", ratio == 1 ? null :
                new XElement("GearBoxTransmission",
                    new XElement("Name", "Gearbox"),
                    new XElement("ProjectGUID", projectGuid),
                    Number("MotorInertia", 0, "kgcm²"),
                    Number("GearRatioNumerator", ratio, ""),
                    Number("GearRatioDenominator", 1, ""),
                    Number("TorqueNoLoadRunning", 0, "Nm"),
                    Enum("Efficiency", "PlanetaryGearing1", "%"))));
    }

    private static XElement Loadcase(MotionDesignInput input, string projectGuid)
    {
        string configuration = input.Vertical ? "2" : "1";
        double incline = input.Vertical ? 90 : 0;
        double mass = input.MassKg ?? 0;

        switch (input.Mechanism)
        {
            case MotionMechanism.Spindle:
            {
                bool trapezoid = input.SpindleType == SpindleType.Trapezoid;
                return new XElement("SpindleDriveLoadcase", new XAttribute("Configuration", configuration),
                    new XElement("Name", "SpindleDriveLoadcase"),
                    new XElement("ProjectGUID", projectGuid),
                    Number("ThreadLead", input.LeadMm ?? 0, "mm"),
                    Number("InertiaSpindle", input.SpindleInertiaKgm2 ?? 0, "kgm²"),
                    Number("MassLoad", mass, "kg"),
                    Number("Inclination", incline, "°"),
                    Number("CounterMass", 0, "kg"),
                    Number("CounterMassForce", 0, "N"),
                    input.FrictionCoefficient is { } mu ? Number("FrictionCoefficient", mu, "")
                        : Enum("FrictionCoefficient", trapezoid ? "SlipSteelOnBronzeLubricated" : "RollSteelOnSteelHard", ""),
                    Enum("Efficiency", trapezoid ? "TrapezoidThreadedSpindle" : "BallScrew", "%"),
                    Number("Gravitation", 9.81, "m/s²"),
                    Number("TorqueNoLoadRunning", 0, "Nm"));
            }
            case MotionMechanism.Belt:
                return new XElement("ConveyorBeltLoadcase", new XAttribute("Configuration", configuration),
                    new XElement("Name", "ConveyorBeltLoadcase"),
                    new XElement("ProjectGUID", projectGuid),
                    Number("DiameterDrivePulley", input.PulleyDiameterMm ?? 0, "mm"),
                    Number("InertiaDrivePulley", 0, "kgcm²"),
                    Number("DiameterIdlerPulley", input.PulleyDiameterMm ?? 0, "mm"),
                    Number("InertiaIdlerPulley", 0, "kgcm²"),
                    Number("DiameterTensionerPulley", 0, "mm"),
                    Number("InertiaTensionerPulley", 0, "kgcm²"),
                    Number("MassLoad", mass, "kg"),
                    Number("BeltMass", 0, "kg"),
                    Number("Inclination", incline, "°"),
                    Number("CounterMass", 0, "kg"),
                    Number("CounterMassForce", 0, "N"),
                    input.FrictionCoefficient is { } beltMu ? Number("FrictionCoefficient", beltMu, "")
                        : Enum("FrictionCoefficient", "RollSteelOnSteelHard", ""),
                    Enum("Efficiency", "ToothedBelt", "%"),
                    Number("Gravitation", 9.81, "m/s²"),
                    Number("TorqueNoLoadRunning", 0, "Nm"));
            default:
                return new XElement("GeneralLoadcase", new XAttribute("Configuration", "1"),
                    new XElement("Name", "GeneralLoadcase"),
                    new XElement("ProjectGUID", projectGuid),
                    Number("Inertia", (input.InertiaKgm2 ?? 0) * 1e4, "kgcm²"),
                    Number("Efficiency", 95, "%"),
                    Number("TorqueNoLoadRunning", 0, "Nm"));
        }
    }

    private static XElement Trajectory(MotionDesignInput input, string projectGuid, string posUnit)
    {
        bool rotary = input.Mechanism == MotionMechanism.Rotary;
        double distance = rotary ? input.AngleDeg ?? 0 : input.StrokeMm ?? 0;
        double move = input.MoveTimeS ?? 0;
        double dwell = input.Dwell;

        var sections = new List<XElement>();
        foreach (var (name, pos) in new[] { ("Move out", distance), ("Move back", -distance) })
        {
            sections.Add(new XElement("AccJerkFraction", new XAttribute("GroupType", "H2HPosDur"),
                new XElement("Name", name),
                new XElement("ProjectGUID", projectGuid),
                Plain("PositionMode", "Relative"),
                Number("Position", pos, posUnit),
                Number("Duration", move, "s"),
                Number("AccelerationTimeFrac", input.AccelFraction ?? DefaultAccelFraction, ""),
                Number("JerkTimeFrac", input.JerkFraction ?? DefaultJerkFraction, "")));
            if (dwell > 0)
                sections.Add(new XElement("RestSection", new XAttribute("GroupType", "Rest"),
                    new XElement("Name", "Dwell"),
                    new XElement("ProjectGUID", projectGuid),
                    Number("Duration", dwell, "s")));
        }

        return new XElement("TrajectoryBlock",
            new XElement("Name", "Trajectory"),
            new XElement("ProjectGUID", projectGuid),
            Number("InitialValue", 0, posUnit),
            new XElement("Sections", sections));
    }

    /// <summary>A constant process force (linear, N) or torque (rotary, N·m) over the whole cycle, when given.</summary>
    private static IEnumerable<XElement> ForceSections(MotionDesignInput input, string projectGuid, bool rotary)
    {
        double? value = rotary ? input.LoadTorqueNm : input.ExternalForceN;
        if (value is not { } force || force == 0) yield break;
        double move = input.MoveTimeS ?? 0;
        yield return new XElement("ForceFcnSection",
            new XElement("Name", "Process force"),
            new XElement("ProjectGUID", projectGuid),
            Number("Force", force, rotary ? "Nm" : "N"),
            Number("Duration", 2 * move + 2 * input.Dwell, "s"));
    }

    private static XElement MotorElement(string code, string projectGuid, bool brake)
    {
        var (unique, generic) = MotorCodes(code);
        return new XElement("MotorAddData",
            new XElement("OrderCode", generic),
            new XElement("UniqueOrderCode", unique),
            new XElement("OrderCodeConfiguration",
                new XElement("Name", "OrderCode"),
                new XElement("ProjectGUID", projectGuid),
                Plain("ShaftDefinition", "SmoothShaft"),
                Plain("FeedbackSystem", "H"),
                Plain("BrakingOption", brake ? "HoldingBrake" : "NoBrake")));
    }

    private static XElement DriveElement(string tag, string code, DriveFamily family, string projectGuid, IReadOnlyList<string> accessories) =>
        new(tag,
            new XElement("OrderCode", code),
            new XElement("UniqueOrderCode", code),
            new XElement("OrderCodeConfiguration",
                new XElement("Name", "OrderCode"),
                new XElement("ProjectGUID", projectGuid),
                family == DriveFamily.AX5000 ? new[] { Plain("DualUseOption", "Limited"), Plain("FirmwareOption", "FW21x") } : null),
            accessories.Count == 0 ? null : new XElement("ChildElements",
                accessories.Select(a => new XElement("Child", new XAttribute("Type", "Accessory"),
                    new XElement("OrderCode", a), new XElement("UniqueOrderCode", a)))));

    private static XElement AxisModule(string driveCode, DriveFamily family, string axisName, string axisGuid, IReadOnlyList<string> accessories) =>
        new("Axis",
            DriveElement("DriveModule", driveCode, family, ZeroGuid, accessories),
            new XElement("Channels",
                new XElement("Channel",
                    new XElement("ChannelIdx", 0),
                    new XElement("Name", axisName),
                    new XElement("GUID", axisGuid))));

    private static XElement DcLinkProperties(DriveFamily family)
    {
        var p = new XElement("Properties", new XElement("Name", "Properties"), new XElement("ProjectGUID", ZeroGuid));
        if (family == DriveFamily.EL72)
        {
            p.Add(Number("UMain", 48, "V"), Plain("PowerSupplyType", "DC"), Number("AdditionalCapacitance", 0, "F"),
                Plain("DriveGroup", "EL72x1"), Number("VoltageTolerance", 0.05, "1"), Plain("BrakeResistanceOption", "BrakeResNone"));
            return p;
        }
        p.Add(Number("UMain", 400, "V"), Plain("PowerSupplyType", "AC3PH"), Number("AdditionalCapacitance", 0, "F"),
            Plain("DriveGroup", family == DriveFamily.AX8000 ? "AX8000" : "AX5000"), Number("VoltageTolerance", 0.05, "1"),
            Number("ChopperThreshold", 840, "V"), Plain("BrakeResistanceOption", "BrakeResIntern"));
        if (family == DriveFamily.AX5000)
            p.Add(Number("RegeneratorLowThreshold", 750, "V"), Number("RegeneratorHighThreshold", 800, "V"));
        return p;
    }

    private static XElement Block(string tag, string name, string projectGuid, IEnumerable<XElement> sections) =>
        new(tag, new XElement("Name", name), new XElement("ProjectGUID", projectGuid), new XElement("Sections", sections));

    private static XElement Utilization(string tag, string projectGuid) =>
        new(tag, new XElement("Name"), new XElement("ProjectGUID", projectGuid),
            Plain("NumberOfCycles", "100"), Plain("NumberOfEndCycles", "5"));

    private static readonly string[] PersonFields = ["PersonName", "Company", "Department", "Street", "ZipCode", "City", "Country", "Telephone", "Email"];

    private static XElement PersonBlock(string tag) =>
        new(tag, new XElement("Name"), new XElement("ProjectGUID", ZeroGuid),
            PersonFields.Select(n => new XElement("Parameter", new XElement("PropertyName", n), new XElement("Value"))));

    private static XElement Number(string name, double value, string unit) =>
        new("Parameter",
            new XElement("PropertyName", name),
            new XElement("Value", new XElement("NumberNode", new XElement("Content", Num(value)))),
            new XElement("Unit", unit.Length == 0 ? null : unit));

    private static XElement Enum(string name, string value, string unit) =>
        new("Parameter",
            new XElement("PropertyName", name),
            new XElement("Value", new XElement("Enum", value)),
            new XElement("Unit", unit.Length == 0 ? null : unit));

    /// <summary>A plain text value without unit element (order-code options, utilisation counts, position mode, DC link enums).</summary>
    private static XElement Plain(string name, string value) =>
        new("Parameter", new XElement("PropertyName", name), new XElement("Value", value));

    internal static string Num(double value) => Math.Round(value, 9).ToString("0.#########", CultureInfo.InvariantCulture);

    private static string Serialize(XDocument doc)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true, IndentChars = "\t", Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false, NewLineChars = "\r\n",
        };
        var sb = new StringBuilder();
        using (var writer = XmlWriter.Create(new Utf8StringWriter(sb), settings)) doc.Save(writer);
        return sb.ToString();
    }

    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => Encoding.UTF8;
    }

    private static string Solution(string name, string projectGuid, string solutionGuid) =>
        "\r\nMicrosoft Visual Studio Solution File, Format Version 12.00\r\n" +
        "# TcXaeShell Solution File, Format Version 11.00\r\n" +
        "VisualStudioVersion = 15.0.34829.251\r\n" +
        "MinimumVisualStudioVersion = 10.0.40219.1\r\n" +
        $"Project(\"{ProjectTypeGuid}\") = \"{name}\", \"{name}\\{name}.tcmdproj\", \"{projectGuid}\"\r\n" +
        "EndProject\r\n" +
        "Global\r\n" +
        "\tGlobalSection(SolutionProperties) = preSolution\r\n" +
        "\t\tHideSolutionNode = FALSE\r\n" +
        "\tEndGlobalSection\r\n" +
        "\tGlobalSection(ExtensibilityGlobals) = postSolution\r\n" +
        $"\t\tSolutionGuid = {solutionGuid}\r\n" +
        "\tEndGlobalSection\r\n" +
        "EndGlobal\r\n";

    private static string ProjectFile(string name, string projectGuid) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<Project DefaultTargets=\"Build\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\r\n" +
        "  <PropertyGroup>\r\n" +
        "    <Name>TwinCAT Motion Designer</Name>\r\n" +
        "    <SchemaVersion>2.0</SchemaVersion>\r\n" +
        $"    <ProjectGuid>{projectGuid.ToLowerInvariant()}</ProjectGuid>\r\n" +
        $"    <AssemblyName>{Escape(name)}</AssemblyName>\r\n" +
        $"    <RootNamespace>{Escape(name)}</RootNamespace>\r\n" +
        "  </PropertyGroup>\r\n" +
        "</Project>";

    private static string Escape(string s) => System.Security.SecurityElement.Escape(s) ?? s;

    /// <summary>A file-system-safe project name (no path characters), or <paramref name="fallback"/>.</summary>
    internal static string SafeName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return cleaned.Length == 0 ? fallback : cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }
}
