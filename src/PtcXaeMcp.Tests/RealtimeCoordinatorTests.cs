using System.Text.Json;
using System.Xml.Linq;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// twincat_realtime_settings / twincat_set_base_time and the cycle-time warnings of twincat_task_configure: RTimeSetDef parsing,
/// the allowed base times, refusals before the logout, the read-back, and the stale task context of a PLC instance.
/// </summary>
public sealed class RealtimeCoordinatorTests
{
    // TIRS ProduceXml as the XAE 3.1.4026.22 returns it for a single real-time CPU with base time 1 ms.
    private static string TirsXml(params (int Id, uint BaseTime)[] cpus) =>
        "<?xml version=\"1.0\"?><TreeItem><ItemName>Echtzeit</ItemName><PathName>TIRS</PathName><ItemType>31</ItemType>" +
        "<RTimeSetDef><RouterMemory>32768</RouterMemory><MaxCPUs>1</MaxCPUs><Affinity>#x1</Affinity><CPUs>" +
        string.Concat(cpus.Select(c => $"<CPU id=\"{c.Id}\"><LoadLimit>80</LoadLimit><BaseTime>{c.BaseTime}</BaseTime><LatencyWarning>0</LatencyWarning></CPU>")) +
        "</CPUs></RTimeSetDef></TreeItem>";

    private const string Instance = "TIPC^FixturePlc^FixturePlc Instance";

    private static string InstanceXml(ulong cycleNs) =>
        $"<TreeItem><ItemName>FixturePlc Instance</ItemName><PathName>{Instance}</PathName><ItemType>57</ItemType><TcModuleInstance><Module>" +
        $"<Contexts><Context><Id>0</Id><Name>PlcTask</Name><ManualConfig><OTCID>#x02010030</OTCID></ManualConfig><Priority>20</Priority>" +
        $"<CycleTime>{cycleNs}</CycleTime></Context></Contexts></Module></TcModuleInstance></TreeItem>";

    // Updates CPU BaseTime like the XAE (unknown CPU or no RTimeSetDef: left as is); TaskDef payloads as the task applier.
    private static string Applier(string path, string current, string payload)
    {
        if (!string.Equals(path, "TIRS", StringComparison.OrdinalIgnoreCase)) return FakeTwinCatSession.TaskDefApplier(path, current, payload);
        var doc = XElement.Parse(current);
        foreach (var cpu in XElement.Parse(payload).Descendants("CPU"))
        {
            var target = doc.Descendants("CPU").FirstOrDefault(c => (string?)c.Attribute("id") == (string?)cpu.Attribute("id"));
            target?.SetElementValue("BaseTime", (string?)cpu.Element("BaseTime"));
        }
        return doc.ToString(SaveOptions.DisableFormatting);
    }

    private static FakeTwinCatSession OpenFake(uint plcCycle = 100000, params (int Id, uint BaseTime)[] cpus)
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ConsumeXmlApplier = Applier };
        fake.TreeItemXml["TIRS"] = TirsXml(cpus.Length == 0 ? [(0, 10000)] : cpus);
        fake.AddTask("TIRT^PlcTask", 20, 350, plcCycle, image: false);
        fake.AddTask("TINC^NC-Task 1 SAF", 4, 501, 20000, image: true);
        fake.PlcTaskLinks.Add("TIRT^PlcTask");
        fake.TreeChildren["TIPC"] = [new TreeChildInfo("FixturePlc", 0)];
        fake.TreeChildren["TIPC^FixturePlc"] = [new TreeChildInfo("FixturePlc Project", 0), new TreeChildInfo("FixturePlc Instance", 57)];
        fake.TreeItemXml[Instance] = InstanceXml((ulong)plcCycle * 100);
        return fake;
    }

    private static bool Changed(FakeTwinCatSession fake) =>
        fake.CallLog.Any(c => c == "LogoutPlc()" || c.StartsWith("ConsumeTreeItemXml", StringComparison.Ordinal) || c == "SaveAll()");

    // ---- XML -----------------------------------------------------------------------------------

    [Fact]
    public void RealtimeSettingsXml_ReadsTheCpusAsTheXaeWritesThem()
    {
        var s = RealtimeSettingsXml.Parse(TirsXml((0, 10000), (2, 5000)))!;

        s.Affinity.Should().Be("#x1");
        s.MaxCpus.Should().Be(1);
        s.Cpus.Should().Equal(new RealtimeCpu(0, 10000, 80), new RealtimeCpu(2, 5000, 80));
    }

    [Theory]
    [InlineData("<TreeItem><ItemName>Echtzeit</ItemName></TreeItem>")]
    [InlineData("not xml")]
    [InlineData("")]
    public void RealtimeSettingsXml_IsNullWithoutRTimeSetDef(string xml) => RealtimeSettingsXml.Parse(xml).Should().BeNull();

    [Fact]
    public void RealtimeSettingsXml_BuildsOnlyTheBaseTimeOfOneCpu() =>
        RealtimeSettingsXml.BuildBaseTime(0, 5000).Should().Be(
            "<TreeItem><RTimeSetDef><CPUs><CPU id=\"0\"><BaseTime>5000</BaseTime></CPU></CPUs></RTimeSetDef></TreeItem>");

    [Fact]
    public void PlcInstanceContextXml_ReadsTheTaskContextInNanoseconds()
    {
        var contexts = PlcInstanceContextXml.Parse(InstanceXml(10_000_000), Instance);

        contexts.Should().Equal(new PlcInstanceContext(Instance, "PlcTask", 10_000_000));
    }

    [Theory]
    [InlineData(0.05, 500u)]
    [InlineData(0.0625, 625u)]
    [InlineData(0.3333, 3333u)]
    [InlineData(0.5, 5000u)]
    [InlineData(1, 10000u)]
    public void TryBaseTimeTicks_TakesTheValuesTheXaeOffers(double ms, uint expected)
    {
        RealtimeCoordinator.TryBaseTimeTicks(ms, out uint ticks).Should().BeNull();
        ticks.Should().Be(expected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.01)]
    [InlineData(0.15)]
    [InlineData(0.7)]
    [InlineData(2)]
    [InlineData(0.33333)]
    [InlineData(double.NaN)]
    public void TryBaseTimeTicks_RefusesEveryOtherValue(double ms) =>
        RealtimeCoordinator.TryBaseTimeTicks(ms, out _).Should().StartWith("[Error]").And.Contain("Allowed: 0.05, 0.0625");

    // ---- realtime settings -----------------------------------------------------------------------

    [Fact]
    public void Settings_ReportsEveryCpuWithBaseTimeInMs()
    {
        var fake = OpenFake(cpus: [(0, 5000)]);

        string result = new RealtimeCoordinator(fake).Settings();

        result.Should().StartWith("1 real-time CPU(s); base time CPU 0: 0.5 ms (5000 x 100 ns).");
        using var json = JsonDocument.Parse(result[result.IndexOf('{')..]);
        var cpu = json.RootElement.GetProperty("cpus")[0];
        cpu.GetProperty("baseTimeMs").GetDouble().Should().Be(0.5);
        cpu.GetProperty("baseTime100ns").GetUInt32().Should().Be(5000);
        cpu.GetProperty("loadLimitPercent").GetInt32().Should().Be(80);
        json.RootElement.GetProperty("allowedBaseTimesMs").GetArrayLength().Should().Be(9);
        Changed(fake).Should().BeFalse();
    }

    [Fact]
    public void Settings_WithoutSolution_IsAnError()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        new RealtimeCoordinator(fake).Settings().Should().StartWith("[Error]");
    }

    // ---- set base time ---------------------------------------------------------------------------

    [Fact]
    public void SetBaseTime_WritesReadsBackAndSaves()
    {
        var fake = OpenFake();

        string result = new RealtimeCoordinator(fake).SetBaseTime(0.5, null);

        result.Should().StartWith("Changed base time of real-time CPU 0 (read-back): 1 ms (10000 x 100 ns) -> 0.5 ms (5000 x 100 ns).");
        result.Should().Contain("Project saved.");
        fake.ConsumedXml.Should().ContainSingle().Which.Xml.Should().Be(RealtimeSettingsXml.BuildBaseTime(0, 5000));
        fake.CallLog.Should().ContainInOrder("LogoutPlc()", "ConsumeTreeItemXml(TIRS)", "SaveAll()");
    }

    [Fact]
    public void SetBaseTime_InvalidValue_IsRefusedBeforeAnyXaeAccess()
    {
        var fake = OpenFake();

        new RealtimeCoordinator(fake).SetBaseTime(0.7, null).Should().StartWith("[Error] baseTimeMs 0.7 is not a base time");
        fake.CallLog.Should().BeEmpty();
    }

    [Fact]
    public void SetBaseTime_TaskNotAMultiple_IsRefusedAndNamesTheTask()
    {
        var fake = OpenFake(plcCycle: 10000); // 1 ms is no multiple of 333.3 µs

        string result = new RealtimeCoordinator(fake).SetBaseTime(0.3333, null);

        result.Should().StartWith("[Error] Base time 0.3333 ms").And.Contain("PlcTask (1 ms (10000 x 100 ns))").And.Contain("Nothing was changed.");
        result.Should().Contain("NC-Task 1 SAF (2 ms (20000 x 100 ns))"); // 20000 % 3333 = 2
        Changed(fake).Should().BeFalse();
    }

    [Fact]
    public void SetBaseTime_SameValue_ChangesNothing()
    {
        var fake = OpenFake();

        new RealtimeCoordinator(fake).SetBaseTime(1, null).Should().Contain("already 1 ms");
        Changed(fake).Should().BeFalse();
    }

    [Fact]
    public void SetBaseTime_SeveralCpusWithoutCpu_IsRefused()
    {
        var fake = OpenFake(cpus: [(0, 10000), (1, 10000)]);

        new RealtimeCoordinator(fake).SetBaseTime(0.5, null).Should().StartWith("[Error] The project has 2 real-time CPUs (0, 1); pass cpu.");
        new RealtimeCoordinator(fake).SetBaseTime(0.5, 3).Should().StartWith("[Error] No real-time CPU 3");
        Changed(fake).Should().BeFalse();
    }

    [Fact]
    public void SetBaseTime_SeveralCpusWithCpu_ChangesOnlyThatOneAndWarns()
    {
        var fake = OpenFake(cpus: [(0, 10000), (1, 10000)]);

        string result = new RealtimeCoordinator(fake).SetBaseTime(0.5, 1);

        result.Should().StartWith("Changed base time of real-time CPU 1").And.Contain("[Warn] The project has 2 real-time CPUs; only CPU 1 changed.");
        RealtimeSettingsXml.Parse(fake.TreeItemXml["TIRS"])!.Cpus.Select(c => c.BaseTime100ns).Should().Equal(10000u, 5000u);
    }

    [Fact]
    public void SetBaseTime_XaeIgnoresTheValue_IsAnErrorWithoutSaving()
    {
        var fake = OpenFake();
        fake.ConsumeXmlApplier = null; // silent no-op

        string result = new RealtimeCoordinator(fake).SetBaseTime(0.5, null);

        result.Should().StartWith("[Error] The XAE did not take base time 0.5 ms").And.Contain("1 ms (10000 x 100 ns)");
        fake.CallLog.Should().NotContain("SaveAll()");
    }

    // ---- task_configure: base time and PLC instance ----------------------------------------------

    [Fact]
    public void TaskConfigure_CycleOfALinkedTask_WarnsAboutTheStalePlcInstance()
    {
        var fake = OpenFake();

        string result = new TaskCoordinator(fake).Configure("PlcTask", null, 2, null, null);

        result.Should().StartWith("Changed task 'TIRT^PlcTask' (read-back): cycle time 10 ms (100000 x 100 ns) -> 2 ms (20000 x 100 ns).");
        result.Should().Contain($"[Warn] The PLC instance '{Instance}' (10 ms (100000 x 100 ns)) still carries the old cycle time of 'PlcTask'")
              .And.Contain("does not update this copy when the task changes");
        fake.ConsumedXml.Should().ContainSingle(); // the instance is never written
    }

    [Fact]
    public void TaskConfigure_PlcInstanceAlreadyCurrent_DoesNotWarn()
    {
        var fake = OpenFake();
        fake.TreeItemXml[Instance] = InstanceXml(2_000_000);

        new TaskCoordinator(fake).Configure("PlcTask", null, 2, null, null).Should().NotContain("[Warn]");
    }

    [Fact]
    public void TaskConfigure_UnlinkedTask_DoesNotReadPlcInstances()
    {
        var fake = OpenFake();

        new TaskCoordinator(fake).Configure("NC-Task 1 SAF", null, 1, null, null).Should().NotContain("[Warn]");
        fake.CallLog.Should().NotContain($"ProduceTreeItemXml({Instance})");
    }

    [Fact]
    public void TaskConfigure_CycleNotAMultipleOfTheBaseTime_Warns()
    {
        var fake = OpenFake(cpus: [(0, 5000)]);
        fake.TreeItemXml[Instance] = InstanceXml(7_000_000);

        new TaskCoordinator(fake).Configure("PlcTask", null, 0.7, null, null)
            .Should().Contain("[Warn] The cycle time 0.7 ms (7000 x 100 ns) is not a whole multiple of the base time 0.5 ms (5000 x 100 ns)");
    }

    [Fact]
    public void TaskConfigure_PriorityOnly_ChecksNeitherBaseTimeNorInstance()
    {
        var fake = OpenFake();

        new TaskCoordinator(fake).Configure("PlcTask", 21, null, null, null).Should().NotContain("[Warn]");
        fake.CallLog.Should().NotContain("ProduceTreeItemXml(TIRS)");
    }
}
