namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>Reads digital channels from the process image of the I/O device on the project's target.</summary>
internal interface IIoImageReader : IDisposable
{
    /// <summary>The value, or the ADS error. Never throws.</summary>
    (bool Value, string? Error) Read(IoImageAddress address);
}

/// <summary><see cref="IIoImageReader"/> over a raw ADS reader.</summary>
internal sealed class RawIoImageReader(IAdsRawReader raw) : IIoImageReader
{
    public (bool Value, string? Error) Read(IoImageAddress address)
    {
        var result = raw.Read(address.IndexGroup, address.IndexOffset, address.Length);
        if (result.AdsError != 0) return (false, $"ADS error {result.AdsError} ({result.AdsErrorName})");
        return result.Data.Length == 0 ? (false, "ADS returned no data") : (result.Data[0] != 0, null);
    }

    public void Dispose() => (raw as IDisposable)?.Dispose();
}
