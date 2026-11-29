using FluentAssertions;
using PtcXaeMcp.WinForms.TwinCat.MotionDesign;

namespace PtcXaeMcp.Tests;

/// <summary>Writing and reading through the coordinator: refusals, overwrite, round trip.</summary>
public sealed class MotionDesignCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ptc-motion-coord-" + Guid.NewGuid().ToString("N"));

    public MotionDesignCoordinatorTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static readonly MotionDesignInput Spindle = new()
    {
        Mechanism = MotionMechanism.Spindle, MassKg = 20, StrokeMm = 200, MoveTimeS = 0.6, DwellTimeS = 0.4, LeadMm = 10,
        DriveFamily = DriveFamily.AX5000, DriveOrderCode = "AX5101-0000-02xx", DriveAccessories = ["AX5805-0000"],
        MotorOrderCode = "AM8031-0CH0-0000", ProjectName = "Demo", AxisName = "X",
    };

    [Fact]
    public void Create_WritesTheArchive_ThatReadReturns()
    {
        string path = Path.Combine(_dir, "axis.tnzip");
        var coordinator = new MotionDesignCoordinator();

        coordinator.Create(Spindle, path, overwrite: false).Should().StartWith($"Written {path}")
            .And.Contain("AM8031-0CH0-0000").And.Contain("AX5101-0000-02xx").And.Contain("AX5805-0000");
        coordinator.Read(path).Should().StartWith("Motion Designer project 'Demo' (format 1.9.1.0): 1 DC link(s), 1 axis/axes.");

        coordinator.Create(Spindle, path, overwrite: false).Should().StartWith("[Error]").And.Contain("already exists");
        coordinator.Create(Spindle, path, overwrite: true).Should().StartWith("Written");
    }

    [Fact]
    public void MissingValues_AreNamed_AndNothingIsWritten()
    {
        string path = Path.Combine(_dir, "axis.tnzip");
        string result = new MotionDesignCoordinator().Create(new MotionDesignInput { Mechanism = MotionMechanism.Belt, MoveTimeS = 1 }, path, false);

        result.Should().StartWith("[Error] Not written. Missing: driveFamily (or drive), massKg, strokeMm, pulleyDiameterMm.");
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public void Rotary_NeedsInertiaAndAngle()
    {
        new MotionDesignCoordinator().Create(new MotionDesignInput { Mechanism = MotionMechanism.Rotary, MoveTimeS = 1, DriveFamily = DriveFamily.EL72 },
                Path.Combine(_dir, "r.tnzip"), false)
            .Should().Contain("Missing: inertiaKgm2, angleDeg.");
    }

    [Theory]
    [InlineData(-5.0, "massKg must be > 0")]
    [InlineData(0.0, "massKg must be > 0")]
    public void InvalidValues_AreRefused(double mass, string expected) =>
        new MotionDesignCoordinator().Create(Spindle with { MassKg = mass }, Path.Combine(_dir, "a.tnzip"), false)
            .Should().StartWith("[Error] Not written.").And.Contain(expected);

    [Fact]
    public void CycleShorterThanTwoMoves_DriveFamilyMismatch_AndBadFractions_AreRefused()
    {
        string result = new MotionDesignCoordinator().Create(
            Spindle with { DwellTimeS = null, CycleTimeS = 1, DriveFamily = DriveFamily.EL72, AccelFraction = 0.7 }, Path.Combine(_dir, "b.tnzip"), false);
        result.Should().Contain("cycleTimeS 1 is shorter than two moves").And.Contain("is an AX5000 drive, but driveFamily is EL72")
            .And.Contain("accelFraction must be in (0, 0.5]");
    }

    [Fact]
    public void WrongExtension_IsRefused() =>
        new MotionDesignCoordinator().Create(Spindle, Path.Combine(_dir, "axis.zip"), false).Should().Contain("must end in .tnzip");
}
