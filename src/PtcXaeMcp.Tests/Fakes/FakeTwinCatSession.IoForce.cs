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

    public IIoImageReader OpenIoImage(int port)
    {
        CallLog.Add($"OpenIoImage({port})");
        return new FakeImage(this);
    }

    private sealed class FakeImage(FakeTwinCatSession owner) : IIoImageReader
    {
        public (bool Value, string? Error) Read(IoImageAddress address) =>
            owner.IoImageRead?.Invoke(address)
            ?? (owner.IoImage.TryGetValue(address.IndexOffset, out bool value) ? (value, null) : (false, "ADS error 1793"));

        public void Dispose() { }
    }
}
