using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>The project line of twincat_get_status names every PLC of the solution (retest 4.6.2 on 4024.22).</summary>
public class EnvironmentStatusDisplayTests
{
    [Fact]
    public void Display_TwoPlcs_NamesBoth() =>
        Assert.Equal("Sol | PLC: OSCAT, Plc2",
            new TwinCatEnvironmentStatus("Sol", "OSCAT", ["OSCAT", "Plc2"], []).Display);

    [Fact]
    public void Display_OnePlc() =>
        Assert.Equal("Sol | PLC: Plc", new TwinCatEnvironmentStatus("Sol", "Plc", ["Plc"], []).Display);

    [Fact]
    public void Display_NoPlc_IsTheProjectOnly() =>
        Assert.Equal("Sol", new TwinCatEnvironmentStatus("Sol", "", ["<no PLC found>"], []).Display);
}
