using System.Runtime.InteropServices;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>#147: StartRestartTwinCAT() after ActivateConfiguration() failed with E_UNEXPECTED on a User-Mode Runtime.</summary>
public sealed class RestartRetryTests
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    private static COMException Unexpected() => new("Schwerwiegender Fehler (0x8000FFFF (E_UNEXPECTED))", RestartRetry.EUnexpected);

    [Fact]
    public void Success_CallsOnce_WithoutNote()
    {
        int calls = 0;

        string? note = RestartRetry.Run(() => calls++, () => TargetStateReading.Of("Run"), _ => throw new InvalidOperationException(), Pause);

        Assert.Null(note);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Unexpected_TargetStillInRun_CallsOnceMore()
    {
        int calls = 0;
        var slept = new List<TimeSpan>();

        string? note = RestartRetry.Run(() => { if (calls++ == 0) throw Unexpected(); },
            () => TargetStateReading.Of("Run"), slept.Add, Pause);

        Assert.Equal(2, calls);
        Assert.Equal([Pause], slept);
        Assert.Contains("called once more", note);
    }

    [Fact]
    public void Unexpected_TargetLeftRun_DoesNotRestartAgain()
    {
        int calls = 0;

        string? note = RestartRetry.Run(() => { calls++; throw Unexpected(); },
            () => TargetStateReading.Of("Config"), _ => { }, Pause);

        Assert.Equal(1, calls);
        Assert.Contains("left Run (Config)", note);
    }

    [Fact]
    public void Unexpected_Twice_Throws()
    {
        Assert.Throws<COMException>(() =>
            RestartRetry.Run(() => throw Unexpected(), () => TargetStateReading.Of("Run"), _ => { }, Pause));
    }

    [Fact]
    public void OtherError_IsNotRetried()
    {
        int calls = 0;

        Assert.Throws<COMException>(() => RestartRetry.Run(
            () => { calls++; throw new COMException("Zugriff verweigert", unchecked((int)0x80070005)); },
            () => TargetStateReading.Of("Run"), _ => { }, Pause));
        Assert.Equal(1, calls);
    }
}
