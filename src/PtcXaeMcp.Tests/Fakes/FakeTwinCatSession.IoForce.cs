using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests.Fakes;

internal sealed partial class FakeTwinCatSession
{
    // ---- I/O force ----------------------------------------------------------

    /// <summary>The open solution's target; null (unknown) by default.</summary>
    public string? ProjectTarget { get; set; }

    public string? ProjectTargetNetId() => ProjectTarget;

    /// <summary>The process image by index offset; a missing address reads as an ADS error.</summary>
    public Dictionary<uint, bool> IoImage { get; } = [];

    public Func<IoImageAddress, (bool Value, string? Error)>? IoImageRead { get; set; }

    /// <summary>The target is silent: every read of the image times out.</summary>
    public bool TargetSilent { get; set; }

    public Dictionary<int, string> TargetAdsStates { get; } = [];

    public TargetStateReading ReadTargetAdsState(int port) =>
        TargetAdsStates.TryGetValue(port, out string? state) ? TargetStateReading.Of(state) : TargetStateReading.Unreachable("no such port");

    public IIoImageReader OpenIoImage(int port)
    {
        CallLog.Add($"OpenIoImage({port})");
        return new FakeImage(this);
    }

    private sealed class FakeImage(FakeTwinCatSession owner) : IIoImageReader
    {
        public IoImageReading Read(IoImageAddress address)
        {
            if (owner.TargetSilent) return new(false, "ADS error 1861", Unreachable: true);
            if (owner.IoImageRead?.Invoke(address) is { } read) return new(read.Value, read.Error);
            return owner.IoImage.TryGetValue(address.IndexOffset, out bool value) ? new(value) : new(false, "ADS error 1793");
        }

        public void Dispose() { }
    }
}
