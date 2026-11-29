using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using PtcXaeMcp.WinForms.TwinCat.MotionDesign;

namespace PtcXaeMcp.Tests;

/// <summary>The written Motion Designer project: archive layout, config.xml structure, and the reader on top of it.</summary>
public sealed class MotionProjectWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-motion-writer-" + Guid.NewGuid().ToString("N"));

    public MotionProjectWriterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static MotionProjectWriter Writer()
    {
        int n = 0;
        return new MotionProjectWriter { NewGuid = () => new Guid(++n, 0, 0, new byte[8]) };
    }

    private static readonly MotionDesignInput LiftingSpindle = new()
    {
        Mechanism = MotionMechanism.Spindle, Vertical = true, SpindleType = SpindleType.Trapezoid, MassKg = 40, StrokeMm = 150,
        MoveTimeS = 1.5, CycleTimeS = 5, LeadMm = 4, SpindleInertiaKgm2 = 0.0001, GearRatio = 3, ExternalForceN = 100,
        DriveFamily = DriveFamily.AX5000, DriveOrderCode = "AX5106-0000-02xx", DriveAccessories = ["AX5805-0000"],
        MotorOrderCode = "AM8022-0BH1-0000", MotorBrake = true, ProjectName = "Test/Project", AxisName = "Z lift",
    };

    [Fact]
    public void SpindleProject_HasTheMotionDesignerLayout()
    {
        var files = Writer().Build(LiftingSpindle);
        var root = XDocument.Parse(files.Config).Root!;

        files.Name.Should().Be("Test_Project", "path characters are replaced");
        root.Name.LocalName.Should().Be("TcMDProject");
        root.Attribute("Version")!.Value.Should().Be("1.9.1.0");
        var dc = root.Element("DClinks")!.Element("TcMDDClink")!;
        Param(dc.Element("Properties")!, "DriveGroup").Should().Be("AX5000");
        Param(dc.Element("Properties")!, "PowerSupplyType").Should().Be("AC3PH");

        var axis = dc.Element("Axes")!.Element("TcMDRotAxis")!;
        axis.Element("Name")!.Value.Should().Be("Z lift");
        var lc = axis.Element("LoadcaseBlock")!.Element("SpindleDriveLoadcase")!;
        lc.Attribute("Configuration")!.Value.Should().Be("2");
        Param(lc, "ThreadLead").Should().Be("4");
        Param(lc, "InertiaSpindle").Should().Be("0.0001");
        Param(lc, "MassLoad").Should().Be("40");
        Param(lc, "Inclination").Should().Be("90");
        Param(lc, "Efficiency").Should().Be("TrapezoidThreadedSpindle");

        var sections = axis.Element("TrajectoryBlock")!.Element("Sections")!.Elements().ToList();
        sections.Select(s => s.Name.LocalName).Should().Equal("AccJerkFraction", "RestSection", "AccJerkFraction", "RestSection");
        Param(sections[0], "Position").Should().Be("150");
        Param(sections[0], "AccelerationTimeFrac").Should().Be("0.333");
        Param(sections[2], "Position").Should().Be("-150");
        Param(sections[1], "Duration").Should().Be("1");

        axis.Element("ForceBlock")!.Element("Sections")!.Elements().Should().ContainSingle();
        axis.Element("OverallGearRatio")!.Value.Should().Be("1*(3/1)");
        axis.Element("Feedconstant")!.Value.Should().Be("1/(1*(3/1))*(0.004*1000)");
        axis.Element("Transmissions")!.Element("GearBoxTransmission").Should().NotBeNull();
        var drive = axis.Element("Drive")!;
        drive.Element("OrderCode")!.Value.Should().Be("AX5106-0000-02xx");
        drive.Element("ChildElements")!.Element("Child")!.Element("OrderCode")!.Value.Should().Be("AX5805-0000");
        axis.Element("MotorAddData")!.Element("OrderCode")!.Value.Should().Be("AM8022-xBxx-0000");
        axis.Element("MotorAddData")!.Element("UniqueOrderCode")!.Value.Should().Be("AM8022-0B00-0000");
        Param(axis.Element("MotorAddData")!.Element("OrderCodeConfiguration")!, "BrakingOption").Should().Be("HoldingBrake");

        var channel = dc.Element("AxisModules")!.Element("Axis")!.Element("Channels")!.Element("Channel")!;
        channel.Element("GUID")!.Value.Should().Be(axis.Element("GUID")!.Value);

        files.Solution.Should().Contain(MotionProjectWriter.ProjectTypeGuid).And.Contain("Test_Project\\Test_Project.tcmdproj");
        files.Project.Should().Contain("<Name>TwinCAT Motion Designer</Name>");
    }

    [Fact]
    public void Ax8000_WritesTheGivenModules_El72_IsA48VDcLink()
    {
        var ax8 = XDocument.Parse(Writer().Build(LiftingSpindle with
        {
            DriveFamily = DriveFamily.AX8000, DriveOrderCode = "ax8108-0x00-0000", DriveAccessories = [], AdditionalModules = ["AX8620-0000-0000"],
            MotorOrderCode = null,
        }).Config).Root!;
        ax8.Descendants("AdditionalModule").Single().Element("OrderCode")!.Value.Should().Be("AX8620-0000-0000");
        ax8.Descendants("Drive").Single().Element("OrderCode")!.Value.Should().Be("AX8108-0x00-0000", "placeholders stay lower case");
        ax8.Descendants("MotorAddData").Should().BeEmpty("no motor given");

        var el = XDocument.Parse(Writer().Build(LiftingSpindle with { DriveFamily = DriveFamily.EL72, DriveOrderCode = "EL7211", DriveAccessories = [] }).Config).Root!;
        var props = el.Descendants("TcMDDClink").Single().Element("Properties")!;
        Param(props, "UMain").Should().Be("48");
        Param(props, "PowerSupplyType").Should().Be("DC");
        Param(props, "DriveGroup").Should().Be("EL72x1");
        el.Descendants("AdditionalModules").Should().BeEmpty();
    }

    [Fact]
    public void RotaryWithoutDwell_UsesTheGeneralLoadcaseAndDegrees()
    {
        var input = new MotionDesignInput
        {
            Mechanism = MotionMechanism.Rotary, AngleDeg = 90, MoveTimeS = 0.5, CycleTimeS = 1, InertiaKgm2 = 0.2,
            DriveFamily = DriveFamily.AX5000, AccelFraction = 0.25, JerkFraction = 0,
        };
        var root = XDocument.Parse(Writer().Build(input).Config).Root!;
        var axis = root.Descendants("TcMDRotAxis").Single();

        Param(axis.Descendants("GeneralLoadcase").Single(), "Inertia").Should().Be("2000", "0.2 kg·m² = 2000 kg·cm²");
        axis.Element("TrajectoryBlock")!.Element("Sections")!.Elements("RestSection").Should().BeEmpty();
        Param(axis.Descendants("AccJerkFraction").First(), "AccelerationTimeFrac").Should().Be("0.25");
        Param(axis.Descendants("AccJerkFraction").First(), "JerkTimeFrac").Should().Be("0");
        axis.Element("Feedconstant")!.Value.Should().Be("1/(1)*(360)");
        axis.Element("Drive").Should().BeNull();
        root.Descendants("AxisModules").Single().HasElements.Should().BeFalse();
    }

    [Fact]
    public void Archive_HasTheXaeLayout_AndReadsBack()
    {
        string path = Path.Combine(_dir, "out.tnzip");
        MotionProjectWriter.WriteArchive(Writer().Build(LiftingSpindle), path);

        using (var zip = ZipFile.OpenRead(path))
            zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(
                "Test_Project.sln", "Test_Project\\Test_Project.tcmdproj", "Test_Project\\config.xml");

        var (summary, error) = MotionProjectReader.Read(path);
        error.Should().BeNull();
        summary!.ProjectName.Should().Be("Test_Project");
        var dc = summary.DcLinks.Single();
        dc.DriveGroup.Should().Be("AX5000");
        dc.Voltage.Should().Be("400 V");
        var axis = dc.Axes.Single();
        axis.Loadcase.Should().Be("SpindleDriveLoadcase");
        axis.Configuration.Should().Be("vertical");
        axis.LoadcaseValues["ThreadLead"].Should().Be("4 mm");
        axis.LoadcaseValues["Efficiency"].Should().Be("TrapezoidThreadedSpindle %");
        axis.Motion.Should().HaveCount(4);
        axis.Motion[0]["Position"].Should().Be("150 mm");
        axis.Motion[0]["groupType"].Should().Be("H2HPosDur");
        axis.Motor.Should().Be("AM8022-0B00-0000");
        axis.MotorBrake.Should().Be("HoldingBrake");
        axis.Drive.Should().Be("AX5106-0000-02xx");
        axis.DriveAccessories.Should().Equal("AX5805-0000");
        axis.ForceSections.Should().Be(1);
        axis.Transmissions.Should().ContainSingle(t => t.StartsWith("GearBoxTransmission"));
    }

    [Fact]
    public void Reader_RefusesWhatIsNoMotionDesignerProject()
    {
        string xml = Path.Combine(_dir, "config.xml");
        File.WriteAllText(xml, "<Other/>");
        MotionProjectReader.Read(xml).Error.Should().Contain("not a Motion Designer project");

        string zip = Path.Combine(_dir, "x.tnzip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("readme.txt");
        MotionProjectReader.Read(zip).Error.Should().Contain("no Motion Designer config.xml");

        MotionProjectReader.Read(Path.Combine(_dir, "missing.tnzip")).Error.Should().StartWith("[Error] File not found");
    }

    [Fact]
    public void Reader_SkipsContactData()
    {
        string xml = Path.Combine(_dir, "config.xml");
        File.WriteAllText(xml, """
            <TcMDProject Version="1.9.1.0"><ProjectName>P</ProjectName><DClinks />
            <UserParam><Parameter><PropertyName>PersonName</PropertyName><Value>Jane Doe</Value></Parameter></UserParam></TcMDProject>
            """);
        var (summary, _) = MotionProjectReader.Read(xml);
        System.Text.Json.JsonSerializer.Serialize(summary).Should().NotContain("Jane Doe");
    }

    [Theory]
    [InlineData("AM8043-0KH1-0000", "AM8043-0K00-0000", "AM8043-xKxx-0000")]
    [InlineData("am8053-5kha-0000", "AM8053-0K00-0000", "AM8053-xKxx-0000")]
    public void MotorCodes_UniqueAndGeneric(string code, string unique, string generic) =>
        MotionProjectWriter.MotorCodes(code).Should().Be((unique, generic));

    private static string? Param(XElement block, string name) =>
        block.Elements("Parameter").FirstOrDefault(p => p.Element("PropertyName")?.Value == name) is { } p
            ? p.Element("Value")!.Element("NumberNode")?.Element("Content")?.Value ?? p.Element("Value")!.Element("Enum")?.Value ?? p.Element("Value")!.Value
            : null;
}
