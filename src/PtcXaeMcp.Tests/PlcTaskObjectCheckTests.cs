using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>The copies of a task's values: PLC task object (.TcTTO), PLC task reference and instance context.</summary>
public sealed class PlcTaskObjectCheckTests : IDisposable
{
    private readonly PlcProjectFixture _plc = new();

    public void Dispose() => _plc.Dispose();

    private FakeTwinCatSession OpenFake()
    {
        var fake = new FakeTwinCatSession
        {
            IsConnected = true,
            SolutionOpen = true,
            ActiveSlnPath = _plc.Solution,
            ConsumeXmlApplier = FakeTwinCatSession.TaskDefApplier,
        };
        fake.AddTask("TIRT^PlcTask1", 20, 350, 100000, image: false);
        fake.PlcTaskLinkDetails.Add(new PlcTaskLink("PLC", "PlcTask", "TIPC^PLC^PLC Project^PlcTask", "TIRT^PlcTask1"));
        return fake;
    }

    [Fact]
    public void Configure_StaleTaskObject_WarnsWithBothValues()
    {
        _plc.AddTaskObject("PlcTask", "10000", "20");
        var fake = OpenFake();

        string result = new TaskCoordinator(fake).Configure("PlcTask1", 5, 1, null, null);

        result.Should().Contain("[Warn] The PLC task object of 'TIPC^PLC^PLC Project^PlcTask'")
            .And.Contain("CycleTime 10000 µs (task: 1000 µs)").And.Contain("priority 20 (task: 5)");
    }

    // The XAE writes the task object only when the priority changes, with the task's values of that moment.
    private FakeTwinCatSession OpenFakeThatFollowsThePriority(List<int?> priorities)
    {
        var fake = OpenFake();
        fake.ConsumeXmlApplier = (path, before, xml) =>
        {
            string after = FakeTwinCatSession.TaskDefApplier(path, before, xml);
            var was = TaskDefXml.Parse(before, "x")!;
            var now = TaskDefXml.Parse(after, "x")!;
            if (was.Priority != now.Priority)
            {
                priorities.Add(now.Priority);
                _plc.AddTaskObject("PlcTask", $"{now.CycleTime100ns / 10}", $"{now.Priority}");
            }
            return after;
        };
        return fake;
    }

    [Fact]
    public void Configure_StaleTaskObject_FollowsThroughThePriority()
    {
        _plc.AddTaskObject("PlcTask", "10000", "20");
        var priorities = new List<int?>();
        var fake = OpenFakeThatFollowsThePriority(priorities);
        fake.AddTask("TIRT^Other", 21, 360, 100000, image: true);

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("CycleTime 1000 µs, as the task").And.NotContain("[Warn] The PLC task object");
        priorities.Should().Equal(19, 20);
        fake.TreeItemXml["TIRT^PlcTask1"].Should().Contain("<Priority>20</Priority>");
    }

    [Fact]
    public void Configure_TaskObjectInLine_LeavesThePriorityAlone()
    {
        _plc.AddTaskObject("PlcTask", "1000", "20");
        var priorities = new List<int?>();

        new TaskCoordinator(OpenFakeThatFollowsThePriority(priorities)).Configure("PlcTask1", null, 1, null, null);

        priorities.Should().BeEmpty();
    }

    [Fact]
    public void Configure_PriorityNotSetBack_WarnsWithTheValueToSet()
    {
        _plc.AddTaskObject("PlcTask", "10000", "20");
        var fake = OpenFake();
        int priorityWrites = 0;
        fake.ConsumeXmlApplier = (path, before, xml) =>
        {
            if (xml.Contains("<Priority>") && ++priorityWrites == 2) return before;
            return FakeTwinCatSession.TaskDefApplier(path, before, xml);
        };

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("setting it back to 20 is not confirmed").And.Contain("twincat_task_configure(priority=20)")
            .And.Contain("[Warn] The PLC task object");
    }

    [Fact]
    public void Configure_TaskObjectInLine_IsConfirmedWithoutWarning()
    {
        _plc.AddTaskObject("PlcTask", "1000", null);
        var fake = OpenFake();

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("PLC task object of 'TIPC^PLC^PLC Project^PlcTask': CycleTime 1000 µs, as the task")
            .And.NotContain("[Warn] The PLC task object");
    }

    [Theory]
    [InlineData("abc", "CycleTime <unreadable> (task: 1000 µs)")]
    [InlineData("", "CycleTime <unreadable> (task: 1000 µs)")]
    public void Configure_UnreadableCycleInTheTaskObject_Warns(string stored, string expected)
    {
        _plc.AddTaskObject("PlcTask", stored, "20");

        string result = new TaskCoordinator(OpenFake()).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("[Warn] The PLC task object").And.Contain(expected);
    }

    [Fact]
    public void Configure_WithoutTaskObjectFile_SaysItWasNotChecked()
    {
        string result = new TaskCoordinator(OpenFake()).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("[Warn] The PLC task object of 'TIPC^PLC^PLC Project^PlcTask' could not be read")
            .And.Contain("was not checked");
    }

    [Fact]
    public void Configure_SaveFailed_DoesNotCompareTheOldFile()
    {
        _plc.AddTaskObject("PlcTask", "10000", "20");
        var fake = OpenFake();
        fake.SaveThrows = new InvalidOperationException("locked");

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("[Warn] The project was not saved, so the PLC task object");
    }

    [Theory]
    [InlineData(false, "[Warn] No PLC task reference is seen to link")]
    [InlineData(true, "\nNo PLC task reference is seen to link")]
    public void Configure_UnlinkedTask_SaysTheContextStepWasSkipped(bool image, string expected)
    {
        var fake = OpenFake();
        fake.PlcTaskLinkDetails.Clear();
        fake.AddTask("TIRT^Other", 30, 360, 100000, image);

        string result = new TaskCoordinator(fake).Configure("Other", null, 1, null, null);

        result.ReplaceLineEndings("\n").Should().Contain(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void List_ReferenceWithoutReadableLink_Warns(string? linked)
    {
        var fake = OpenFake();
        fake.PlcTaskLinkDetails[0] = fake.PlcTaskLinkDetails[0] with { LinkedTask = linked };

        string result = new TaskCoordinator(fake).List();

        result.Should().Contain("[Warn] PLC task reference 'TIPC^PLC^PLC Project^PlcTask': its LinkedTask is empty or unreadable");
    }

    [Fact]
    public void List_TaskWithoutReadableTaskDef_IsNamed()
    {
        var fake = OpenFake();
        fake.TaskPaths.Add("TIRT^Broken");
        fake.TreeItemXml["TIRT^Broken"] = "<TreeItem/>";

        string result = new TaskCoordinator(fake).List();

        result.Should().Contain("Task 'TIRT^Broken' carries no readable TaskDef");
    }

    [Fact]
    public void Configure_NoInstanceContextOfTheTask_Warns()
    {
        var fake = OpenFake();
        fake.TreeChildren["TIPC"] = [];

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("[Warn] No PLC instance has a task context of 'PlcTask1'");
    }

    [Fact]
    public void Configure_UnreadableContextCycle_Warns()
    {
        var fake = OpenFake();
        fake.TreeChildren["TIPC"] = [new TreeChildInfo("PLC", 56)];
        fake.TreeChildren["TIPC^PLC"] = [new TreeChildInfo("PLC Instance", PlcInstanceContextXml.InstanceItemType)];
        fake.TreeItemXml["TIPC^PLC^PLC Instance"] =
            "<TreeItem><TcModuleInstance><Module><Contexts><Context><Name>PlcTask1</Name></Context></Contexts></Module></TcModuleInstance></TreeItem>";

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("in the task context of 'PlcTask1' is unreadable");
    }

    [Fact]
    public void Configure_UnreadableBaseTime_IsSaid()
    {
        string result = new TaskCoordinator(OpenFake()).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("[Warn] The base time of the real-time settings could not be read");
    }

    [Fact]
    public void PlcTaskCreate_ComparesTheNewTaskObject()
    {
        _plc.AddTaskObject("FastTask", "10000", "20");
        var fake = new FakeTwinCatSession
        {
            IsConnected = true, SolutionOpen = true, ActiveSlnPath = _plc.Solution, PlcTaskPlcName = "PLC",
        };

        string result = new PlcTaskCoordinator(fake).Create("FastTask", 2, 30, null, null);

        result.Should().Contain("[Warn] The PLC task object of")
            .And.Contain("CycleTime 10000 µs (task: 2000 µs)").And.Contain("priority 20 (task: 30)");
    }

    [Fact]
    public void Configure_ContextNamedAfterTheReference_ReportsTheOldCycle()
    {
        var fake = OpenFake();
        fake.TreeItemXml["TIRT^PlcTask1"] = fake.TreeItemXml["TIRT^PlcTask1"].Replace("<TreeItem>", "<TreeItem><ObjectId>#x02010030</ObjectId>");
        fake.TreeChildren["TIPC"] = [new TreeChildInfo("PLC", 56)];
        fake.TreeChildren["TIPC^PLC"] = [new TreeChildInfo("PLC Instance", PlcInstanceContextXml.InstanceItemType)];
        fake.TreeItemXml["TIPC^PLC^PLC Instance"] =
            "<TreeItem><Disabled>false</Disabled><TcModuleInstance><Module><Contexts><Context><Name>PlcTask</Name>" +
            "<ManualConfig><OTCID>#x02010030</OTCID></ManualConfig><CycleTime>10000000</CycleTime></Context></Contexts></Module></TcModuleInstance></TreeItem>";

        string result = new TaskCoordinator(fake).Configure("PlcTask1", null, 1, null, null);

        result.Should().Contain("still carries 10 ms");
        result.Should().NotContain("<unreadable>");
    }
}
