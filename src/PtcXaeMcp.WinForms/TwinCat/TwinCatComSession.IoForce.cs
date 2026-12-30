#if TWINCAT
namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    public IIoImageReader OpenIoImage(int port) =>
        new RawIoImageReader(new AdsRawClient(ResolveAmsNetId(AdsTargetNetId.ProjectKeyword), port, timeoutMs: 2000));
}
#endif
