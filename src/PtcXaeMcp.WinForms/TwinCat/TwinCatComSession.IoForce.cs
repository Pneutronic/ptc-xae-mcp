#if TWINCAT
namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    public IIoImageReader OpenIoImage(int port) =>
        new RawIoImageReader(new AdsRawClient(ResolveAmsNetId(AdsTargetNetId.ProjectKeyword), port, timeoutMs: 2000));

    public TargetStateReading ReadTargetAdsState(int port)
    {
        using var reader = TargetStateReader.Open(ResolveAmsNetId(AdsTargetNetId.ProjectKeyword), port);
        return reader.Read();
    }
}
#endif
