using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>Issue #136: placeholders of referenced libraries can be listed and pinned without a direct reference.</summary>
public class IndirectPlaceholderTests
{
    private const string Plcproj = """
        <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <ItemGroup>
            <PlaceholderReference Include="Library_A">
              <DefaultResolution>Library_A, * (Sample Vendor)</DefaultResolution>
            </PlaceholderReference>
          </ItemGroup>
          <ItemGroup>
            <PlaceholderResolution Include="Library_A">
              <Resolution>Library_A, 1.2.0.0 (Sample Vendor)</Resolution>
            </PlaceholderResolution>
            <PlaceholderResolution Include="Tc3_EventLogger">
              <Resolution>Tc3_EventLogger, 3.1.30.0 (Beckhoff Automation GmbH)</Resolution>
            </PlaceholderResolution>
          </ItemGroup>
        </Project>
        """;

    private static string Temp(string content)
    {
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".plcproj");
        File.WriteAllText(tmp, content);
        return tmp;
    }

    [Fact]
    public void ListIndirectPlaceholderPins_ListsOnlyPinsWithoutADirectReference()
    {
        string tmp = Temp(Plcproj);
        try
        {
            var pins = LibraryParsing.ListIndirectPlaceholderPins(tmp);
            var pin = Assert.Single(pins);
            Assert.Equal("Tc3_EventLogger", pin.Placeholder);
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Upsert_AllowIndirect_AddsAPinWithoutAReference_NextToTheOtherPins()
    {
        string tmp = Temp(Plcproj);
        try
        {
            const string resolution = "Tc3_EtherCATDiag, 1.0.14.0 (Beckhoff Automation GmbH)";
            LibraryParsing.UpsertPlaceholderResolutionInPlcproj(tmp, "Tc3_EtherCATDiag", resolution, allowIndirect: true);

            var pins = LibraryParsing.ListIndirectPlaceholderPins(tmp);
            Assert.Contains(pins, p => p.Placeholder == "Tc3_EtherCATDiag" && p.Resolution == resolution);
            Assert.DoesNotContain("PlaceholderReference Include=\"Tc3_EtherCATDiag\"", File.ReadAllText(tmp), StringComparison.Ordinal);
            // A direct reference is not created, so the direct list is unchanged.
            Assert.Single(LibraryParsing.ListReferencesFromPlcproj(tmp));
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Upsert_WithoutAllowIndirect_StillRefusesAnUnreferencedPlaceholder()
    {
        string tmp = Temp(Plcproj);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                LibraryParsing.UpsertPlaceholderResolutionInPlcproj(tmp, "Tc3_EtherCATDiag", "Tc3_EtherCATDiag, 1.0.14.0 (Beckhoff Automation GmbH)"));
        }
        finally { File.Delete(tmp); }
    }

    private static FakeTwinCatSession Session()
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true };
        fake.LibraryReferences.Add(new LibraryReference("Library_A", "1.2.0.0", "Sample Vendor", "Library_A",
            "Library_A, 1.2.0.0 (Sample Vendor)", LibrarySource.Xae, null, null));
        return fake;
    }

    [Fact]
    public void Coordinator_PinsAnIndirectPlaceholder_AndReadsItBack()
    {
        var fake = Session();
        var (summary, pins) = new LibraryCoordinator(fake).PinIndirectPlaceholder("Tc3_EtherCATDiag", "1.0.14.0", "Beckhoff Automation GmbH");
        Assert.False(summary.StartsWith("[Error]", StringComparison.Ordinal), summary);
        Assert.Contains(pins, p => p.Resolution == "Tc3_EtherCATDiag, 1.0.14.0 (Beckhoff Automation GmbH)");
    }

    [Fact]
    public void Coordinator_PinThatDoesNotLand_IsAnError()
    {
        var fake = Session();
        fake.PinIgnoresWrite = true;
        var (summary, _) = new LibraryCoordinator(fake).PinIndirectPlaceholder("Tc3_EtherCATDiag", "1.0.14.0", "Beckhoff Automation GmbH");
        Assert.StartsWith("[Error]", summary);
        Assert.Contains("did not take effect", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Coordinator_RefusesADirectReference_AndAMissingCompany()
    {
        var fake = Session();
        var coordinator = new LibraryCoordinator(fake);
        Assert.Contains("direct reference", coordinator.PinIndirectPlaceholder("Library_A", "1.3.0.0", "Sample Vendor").Summary, StringComparison.Ordinal);
        Assert.Contains("company is required", coordinator.PinIndirectPlaceholder("Tc3_EtherCATDiag", "1.0.14.0", null).Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(fake.CallLog, c => c.StartsWith("PinIndirectPlaceholder", StringComparison.Ordinal));
    }

    [Fact]
    public void SetVersion_OfAnUnreferencedName_PointsToIndirectPlaceholder()
    {
        var (summary, _) = new LibraryCoordinator(Session()).SetVersion("Tc3_EtherCATDiag", "1.0.14.0", null);
        Assert.StartsWith("[Error]", summary);
        Assert.Contains("indirectPlaceholder=true", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void TextFormat_ListsIndirectPins()
    {
        string text = LibraryReferenceFormat.AppendIndirectPins("Found 1 library reference.",
            new[] { new PlaceholderPin("Tc3_EventLogger", "Tc3_EventLogger, 3.1.30.0 (Beckhoff Automation GmbH)") });
        Assert.Contains("Pins of indirect placeholders", text, StringComparison.Ordinal);
        Assert.Contains("Tc3_EventLogger: Tc3_EventLogger, 3.1.30.0", text, StringComparison.Ordinal);
    }
}
