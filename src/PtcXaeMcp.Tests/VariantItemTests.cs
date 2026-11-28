using System.Text.Json;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

public class NcAxisIoTypeXmlTests
{
    // Shape of a live axis ProduceXml (XAE 3.1.4026): a fresh axis has no AxisIoType, EncType 1, DrvType 5.
    private const string FreshAxis =
        "<TreeItem><ItemName>Axis 1</ItemName><NcAxisDef><AxisType>1</AxisType>" +
        "<Encoder><EncType>1</EncType></Encoder><Drive><DrvType>5</DrvType></Drive></NcAxisDef></TreeItem>";

    private const string CoeAxis =
        "<TreeItem><ItemName>Axis 1</ItemName><NcAxisDef><AxisType>1</AxisType><AxisIoType>CANopen-DS402</AxisIoType>" +
        "<Encoder><EncType>19</EncType></Encoder><Drive><DrvType>16</DrvType></Drive></NcAxisDef></TreeItem>";

    [Fact]
    public void Read_FreshAxis_HasTheSimulationEncoder()
    {
        var t = NcAxisIoTypeXml.TryRead(FreshAxis)!;
        Assert.Equal(new NcAxisIoType(null, "1", "5"), t);
        Assert.True(t.HasSimulationEncoder);
    }

    [Fact]
    public void Read_CoeAxis_HasARealEncoder()
    {
        var t = NcAxisIoTypeXml.TryRead(CoeAxis)!;
        Assert.Equal(new NcAxisIoType("CANopen-DS402", "19", "16"), t);
        Assert.False(t.HasSimulationEncoder);
    }

    [Fact]
    public void Read_WithoutEncoderOrDriveType_IsNull()
    {
        Assert.Null(NcAxisIoTypeXml.TryRead("<TreeItem><NcAxisDef/></TreeItem>"));
        Assert.Null(NcAxisIoTypeXml.TryRead("<TreeItem><NcAxisDef><Encoder><EncType>1</EncType></Encoder></NcAxisDef></TreeItem>"));
        Assert.Null(NcAxisIoTypeXml.TryRead("not xml"));
    }
}

public class VariantSimulationXmlTests
{
    private const string Axis = "TINC^NC-Task 1 SAF^Axes^Axis 2";

    // Shapes read live from ProjectVariantItems (XAE 3.1.4026): equal settings share one Variant element.
    private const string Shared =
        "<?xml version=\"1.0\"?><ProjectVariants>" +
        "<Item Name=\"TIID^Device 1 (EtherCAT)\" PvUseDisable=\"true\"><Variant><Name>Machine</Name><Name>Simulation</Name></Variant></Item>" +
        "<Item Name=\"" + Axis + "\" PvUseSimulation=\"true\"><Variant><Name>Machine</Name><Name>Simulation</Name>" +
        "<IoMapping Type=\"5007\"/><Simulation Enable=\"false\"/></Variant></Item></ProjectVariants>";

    private const string Split =
        "<ProjectVariants><Item Name=\"" + Axis + "\" PvUseSimulation=\"true\">" +
        "<Variant><Name>Machine</Name><Simulation Enable=\"false\"/></Variant>" +
        "<Variant><Name>Simulation</Name><Simulation Enable=\"true\"/></Variant></Item></ProjectVariants>";

    [Fact]
    public void Read_SharedAndSplitEntries()
    {
        Assert.False(VariantSimulationXml.TryRead(Shared, Axis, "Simulation"));
        Assert.False(VariantSimulationXml.TryRead(Split, Axis, "machine"));
        Assert.True(VariantSimulationXml.TryRead(Split, Axis.ToLowerInvariant(), "Simulation"));
    }

    [Fact]
    public void Read_MissingItemOrVariant_IsNull()
    {
        Assert.Null(VariantSimulationXml.TryRead(Split, "TIID^Nope", "Machine"));
        Assert.Null(VariantSimulationXml.TryRead(Split, Axis, "Other"));
        Assert.Null(VariantSimulationXml.TryRead(Shared, "TIID^Device 1 (EtherCAT)", "Machine"));
        Assert.Null(VariantSimulationXml.TryRead("", Axis, "Machine"));
    }

    [Fact]
    public void Set_InASharedEntry_SplitsTheVariantOffAndKeepsItsOtherSettings()
    {
        string xml = VariantSimulationXml.TrySet(Shared, Axis, "Simulation", true, out string? error)!;

        Assert.Null(error);
        Assert.True(VariantSimulationXml.TryRead(xml, Axis, "Simulation"));
        Assert.False(VariantSimulationXml.TryRead(xml, Axis, "Machine"));
        var item = System.Xml.Linq.XDocument.Parse(xml).Descendants("Item").Single(i => (string?)i.Attribute("Name") == Axis);
        var sim = item.Elements("Variant").Single(v => v.Elements("Name").Any(n => n.Value == "Simulation"));
        Assert.Single(sim.Elements("Name"));
        Assert.NotNull(sim.Element("IoMapping"));
        Assert.StartsWith("<?xml", xml);
        Assert.Contains("TIID^Device 1 (EtherCAT)", xml);
    }

    [Fact]
    public void Set_InAnOwnEntry_ChangesOnlyThatVariant()
    {
        string xml = VariantSimulationXml.TrySet(Split, Axis, "Machine", true, out _)!;
        Assert.True(VariantSimulationXml.TryRead(xml, Axis, "Machine"));
        Assert.True(VariantSimulationXml.TryRead(xml, Axis, "Simulation"));
        Assert.Equal(2, System.Xml.Linq.XDocument.Parse(xml).Descendants("Variant").Count());
    }

    [Fact]
    public void Set_ItemWithoutSimulationEntry_IsRefused()
    {
        Assert.Null(VariantSimulationXml.TrySet(Shared, "TIID^Device 1 (EtherCAT)", "Machine", true, out string? error));
        Assert.Contains("no Simulation entry", error);
        Assert.Null(VariantSimulationXml.TrySet(Shared, "TINC^NC-Task 1 SAF", "Machine", true, out _));
    }
}

public class VariantItemCoordinatorTests
{
    private const string Path = "TIID^Device 1";
    private const string Axis = "TINC^NC-Task 1 SAF^Axes^Axis 1";
    private const string Task = "TINC^NC-Task 1 SAF";

    private static FakeTwinCatSession Session(string active = "Machine")
    {
        var s = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        s.FakeVariantStatus = new VariantStatusResult(active, ["Machine", "Simulation"], []);
        s.FakeVariantItems[Path] = new FakeVariantItem { IsIoDevice = true };
        s.FakeVariantItems[Axis] = new FakeVariantItem { IsNcAxis = true };
        s.FakeVariantItems[Task] = new FakeVariantItem();
        return s;
    }

    [Fact]
    public void SetItem_Disabled_EnablesFlagThenSwitchesThenWritesThenRestores()
    {
        var fake = Session(active: "Machine");
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        Assert.DoesNotContain("[Error]", result);
        var log = fake.CallLog.Where(c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal)
                                          || c.StartsWith("SetActiveVariant", StringComparison.Ordinal)
                                          || c.StartsWith("WriteVariantItemValue", StringComparison.Ordinal)
                                          || c.StartsWith("SaveVariantChanges", StringComparison.Ordinal)).ToList();
        Assert.Equal(
        [
            $"SetVariantFlags({Path}, pvDisable=True, pvSimulation=False)",
            "SetActiveVariant(Simulation)",
            $"WriteVariantItemValue({Path}, disabled=True, simulation=)",
            "SetActiveVariant(Machine)",          // matrix read: Machine
            "SetActiveVariant(Simulation)",       // matrix read: Simulation
            "SetActiveVariant(Machine)",          // final restore
            "SaveVariantChanges()",
        ], log);
        Assert.Equal("Machine", fake.FakeVariantStatus.ActiveVariant);
    }

    [Fact]
    public void SetItem_ReturnsTheValueForAllVariants()
    {
        var fake = Session(active: "Machine");
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        var items = JsonDocument.Parse(result).RootElement.GetProperty("variants");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("Machine", items[0].GetProperty("variant").GetString());
        Assert.False(items[0].GetProperty("disabled").GetBoolean());
        Assert.Equal("Simulation", items[1].GetProperty("variant").GetString());
        Assert.True(items[1].GetProperty("disabled").GetBoolean());
    }

    [Fact]
    public void SetItem_FlagAlreadySet_IsNotSetAgain()
    {
        var fake = Session();
        fake.FakeVariantItems[Path].PvDisable = true;
        new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_WriteThrows_RestoresTheActiveVariantAndReportsOneError()
    {
        var fake = Session(active: "Machine");
        fake.WriteVariantItemThrows = new InvalidOperationException("no luck");
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        Assert.StartsWith("[Error]", result);
        Assert.DoesNotContain("[Error] [Error]", result);
        Assert.Contains("no luck", result);
        Assert.Equal("Machine", fake.FakeVariantStatus.ActiveVariant);
        Assert.DoesNotContain("SaveVariantChanges()", fake.CallLog);
    }

    [Fact]
    public void SetItem_SwitchThrows_StillRestores()
    {
        var fake = Session(active: "Machine");
        fake.SetActiveVariantThrows = new InvalidOperationException("switch failed");
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        Assert.StartsWith("[Error]", result);
        Assert.Equal("Machine", fake.FakeVariantStatus.ActiveVariant);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("WriteVariantItemValue", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_TargetIsActiveVariant_DoesNotSwitchForTheWrite()
    {
        var fake = Session(active: "Simulation");
        new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null);

        int write = fake.CallLog.IndexOf($"WriteVariantItemValue({Path}, disabled=True, simulation=)");
        Assert.True(write >= 0);
        Assert.DoesNotContain("SetActiveVariant(Simulation)", fake.CallLog.Take(write));
        Assert.Equal("Simulation", fake.FakeVariantStatus.ActiveVariant);
    }

    [Fact]
    public void SetItem_Simulation_OnItemWithoutSimulationMode_IsRefusedBeforeAnyChange()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem(Task, "Simulation", null, true);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("NC axes and I/O devices", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetActiveVariant", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_Simulation_TurnsOnPvSimulationBeforeWriting()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem(Axis, "Simulation", null, true);

        Assert.DoesNotContain("[Error]", result);
        int flags = fake.CallLog.IndexOf($"SetVariantFlags({Axis}, pvDisable=False, pvSimulation=True)");
        int write = fake.CallLog.IndexOf($"WriteVariantItemValue({Axis}, disabled=, simulation=True)");
        Assert.True(flags >= 0 && write > flags, string.Join(" | ", fake.CallLog));
    }

    [Fact]
    public void SetItem_Simulation_OnlyTheTargetVariantChanges()
    {
        var fake = Session(active: "Machine");
        string result = new VariantEditingCoordinator(fake).SetItem(Axis, "Simulation", null, true);

        var rows = JsonDocument.Parse(result).RootElement.GetProperty("variants");
        Assert.Equal("Machine", rows[0].GetProperty("variant").GetString());
        Assert.False(rows[0].GetProperty("simulation").GetBoolean());
        Assert.Equal("Simulation", rows[1].GetProperty("variant").GetString());
        Assert.True(rows[1].GetProperty("simulation").GetBoolean());
        Assert.Equal("Machine", fake.FakeVariantStatus.ActiveVariant);
        Assert.Contains("SaveVariantChanges()", fake.CallLog);
    }

    [Fact]
    public void SetItem_Simulation_OnTheEtherCatMaster_IsAllowed()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Machine", null, false);

        Assert.DoesNotContain("[Error]", result);
        Assert.Contains($"WriteVariantItemValue({Path}, disabled=, simulation=False)", fake.CallLog);
    }

    [Fact]
    public void SetItem_Simulation_FlagAlreadyOn_IsNotSetAgain()
    {
        var fake = Session();
        fake.FakeVariantItems[Axis].PvSimulation = true;
        new VariantEditingCoordinator(fake).SetItem(Axis, "Simulation", null, true);

        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_Simulation_AxisWithSimulationEncoder_IsRefusedBeforeAnyChange()
    {
        var fake = Session();
        fake.FakeVariantItems[Axis].AxisType = new NcAxisIoType(null, "1", "5");
        string result = new VariantEditingCoordinator(fake).SetItem(Axis, "Simulation", null, true);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("simulation encoder", result);
        Assert.Contains("twincat_configure_axis", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_Simulation_AxisWithoutAxisType_IsRefusedBeforeAnyChange()
    {
        var fake = Session();
        fake.FakeVariantItems[Axis].AxisType = null;
        string result = new VariantEditingCoordinator(fake).SetItem(Axis, "Simulation", null, true);

        Assert.StartsWith("[Error]", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_UnknownVariant_ErrorBeforeAnyChange()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Nope", true, null);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("Unknown variant", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetVariantFlags", StringComparison.Ordinal));
    }

    [Fact]
    public void SetItem_GroupAsVariant_IsRefused()
    {
        var fake = Session();
        fake.FakeVariantStatus = fake.FakeVariantStatus with { Groups = [new VariantGroupEntry("AllSim", ["Simulation"])] };
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "[AllSim]", true, null);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("single variant", result);
    }

    [Fact]
    public void SetItem_UnknownItem_ErrorBeforeAnyChange()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem("TIID^Nope", "Simulation", true, null);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("TIID^Nope", result);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("SetActiveVariant", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "Simulation")]
    [InlineData(Path, "")]
    public void SetItem_MissingArguments_Error(string path, string variant)
    {
        var fake = Session();
        Assert.StartsWith("[Error]", new VariantEditingCoordinator(fake).SetItem(path, variant, true, null));
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void SetItem_NothingToSet_Error()
    {
        var fake = Session();
        string result = new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", null, null);

        Assert.StartsWith("[Error]", result);
        Assert.Contains("disabled", result);
        Assert.Empty(fake.CallLog);
    }

    [Fact]
    public void SetItem_NoSolution_Error()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = false };
        Assert.StartsWith("[Error]", new VariantEditingCoordinator(fake).SetItem(Path, "Simulation", true, null));
    }
}
