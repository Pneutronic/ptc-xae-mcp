using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>After a successful build: AT %I*/%Q* variables without process-image nodes below the PLC instance.</summary>
public sealed class PlcProcessImageCheckTests : IDisposable
{
    private readonly PlcProjectFixture _plc = new();

    public void Dispose() => _plc.Dispose();

    private FakeTwinCatSession Fake(params string[] instanceChildren)
    {
        var fake = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, ActiveSlnPath = _plc.Solution };
        fake.TreeChildren["TIPC"] = [new TreeChildInfo("PLC", 56)];
        fake.TreeChildren["TIPC^PLC"] = [new TreeChildInfo("PLC Instance", PlcInstanceContextXml.InstanceItemType)];
        fake.TreeChildren["TIPC^PLC^PLC Instance"] = instanceChildren.Select(n => new TreeChildInfo(n, 0)).ToList();
        return fake;
    }

    [Fact]
    public void WithoutImageNodes_WarnsAndNamesTheRefreshTool()
    {
        _plc.AddGvl("GVL", "VAR_GLOBAL\n  bIn AT %I* : BOOL;\nEND_VAR");

        string result = PlcProcessImageCheck.Append(Fake("PLC"), "Build succeeded.", true, "PLC");

        result.Should().Contain("[Warn] PLC 'PLC' declares AT %I*/%Q* variables")
            .And.Contain("'TIPC^PLC^PLC Instance'").And.Contain("twincat_plc_refresh_contexts");
    }

    [Theory]
    [InlineData("PlcTask Inputs")]
    [InlineData("PlcTask Outputs")]
    public void WithImageNodes_SaysNothing(string node)
    {
        _plc.AddGvl("GVL", "VAR_GLOBAL\n  bOut AT %Q* : BOOL;\nEND_VAR");

        PlcProcessImageCheck.Append(Fake(node), "Build succeeded.", true, null).Should().Be("Build succeeded.");
    }

    [Theory]
    [InlineData("VAR_GLOBAL\n  b : BOOL; // AT %I*\nEND_VAR")]
    [InlineData("VAR_GLOBAL\n  (* x AT %Q* : BOOL; *)\n  s : STRING := 'AT %I*';\nEND_VAR")]
    public void AddressOnlyInCommentOrString_IsNoDeclaration(string declaration)
    {
        _plc.AddGvl("GVL", declaration);

        PlcProcessImageCheck.Append(Fake(), "Build succeeded.", true, null).Should().Be("Build succeeded.");
    }

    [Fact]
    public void FailedBuild_IsNotChecked()
    {
        _plc.AddGvl("GVL", "VAR_GLOBAL\n  bIn AT %I* : BOOL;\nEND_VAR");

        PlcProcessImageCheck.Append(Fake(), "Build failed.", false, null).Should().Be("Build failed.");
    }

    [Fact]
    public void BuildPlc_AppendsTheWarning()
    {
        _plc.AddGvl("GVL", "VAR_GLOBAL\n  bIn AT %I* : BOOL;\nEND_VAR");
        var fake = Fake();

        new BuildCoordinator(fake).BuildPlc("PLC").Should().Contain("twincat_plc_refresh_contexts");
    }
}
