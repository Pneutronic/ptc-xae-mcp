namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>One read of a channel. <c>Unreachable</c>: nothing on the target answered, so its state is unknown.</summary>
internal readonly record struct IoImageReading(bool Value, string? Error = null, bool Unreachable = false);

/// <summary>Reads digital channels from the process image of the I/O device on the project's target.</summary>
internal interface IIoImageReader : IDisposable
{
    /// <summary>The value, or the ADS error. Never throws.</summary>
    IoImageReading Read(IoImageAddress address);
}

/// <summary><see cref="IIoImageReader"/> over a raw ADS reader.</summary>
internal sealed class RawIoImageReader(IAdsRawReader raw) : IIoImageReader
{
    public IoImageReading Read(IoImageAddress address)
    {
        var result = raw.Read(address.IndexGroup, address.IndexOffset, address.Length);
        if (result.AdsError != 0) return new(false, $"ADS error {result.AdsError} ({result.AdsErrorName})", !AnsweredByTarget(result.AdsError));
        return result.Data.Length == 0 ? new(false, "ADS returned no data") : new(result.Data[0] != 0);
    }

    // 6 = the port is not there (the I/O driver is down), 0x700..0x73F = an ADS device refused. Router and client errors
    // (7 machine not found, 0x745 timeout) come from this side: the target may well run on.
    internal static bool AnsweredByTarget(uint adsError) => adsError is 6 or (>= 0x700 and < 0x740);

    public void Dispose() => (raw as IDisposable)?.Dispose();
}
