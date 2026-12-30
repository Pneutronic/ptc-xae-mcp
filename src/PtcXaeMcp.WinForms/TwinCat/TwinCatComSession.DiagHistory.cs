namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    // The tree access (device XML of the box: identity, ADS address, ESI file) is the only COM part; the ADS reads and
    // the decoding are DiagHistoryReader.
    public DiagHistoryResult ReadDiagHistory(string treePath, int? limit, int timeoutMs)
    {
        var (xml, targetNetId) = ComBusyRetry.Run(() =>
        {
            dynamic dte = GetActiveTcDte();
            object sysMan = RequireSystemManager(dte);
            dynamic? node = LookupTreeItemOrNull(sysMan, treePath)
                ?? throw new InvalidOperationException($"Tree path not found: {treePath}");
            string produced = ComCall.ReadProp(() => (string?)node.ProduceXml(false) ?? string.Empty, string.Empty);
            return (produced, ProjectTargetNetIdOrNull());
        }, OpenTimeout);

        var (vendorId, productCode, revisionNo, slaveType) = ParseCoeSlaveIdentity(xml);

        var (rawNetId, port) = EtherCatProjection.ParseSlaveAddress(xml);
        if (rawNetId is null || port is null)
            throw new InvalidOperationException(
                $"'{treePath}' has no usable ADS address (EtherCAT/AmsAddress) in its device XML — is it an EtherCAT box?");
        string netId = EtherCatProjection.ApplyTargetPrefix(rawNetId, targetNetId, out _, LocalAmsNetIdResolver.Shared.Resolve().NetId)
            ?? throw new InvalidOperationException(
                $"The master NetId {rawNetId} of '{treePath}' is relative to the target and no target NetId is known.");

        // Texts from the ESI. A missing ESI only costs the texts; an ESI whose dictionary lacks 0x10F3 means the slave
        // type has no diagnosis history (most simple terminals), so the call is refused before any ADS read.
        string? esiPath = EsiLocator.LocateFromXml(xml);
        if (esiPath is null && EsiLocator.FindEsiDirectory() is { } esiDir)
            esiPath = EsiLocator.FindEsiFile(esiDir, vendorId, productCode);
        var (texts, esiNote) = EsiDiagTexts.Load(esiPath, productCode, revisionNo, slaveType);

#if TWINCAT
        using var client = new AdsRawClient(netId, port.Value, timeoutMs);
        var readout = new DiagHistoryReader(new RetryOnTimeoutReader(client), texts, $"{netId}:{port}").Read(limit);
        return new DiagHistoryResult(treePath, slaveType, netId, port.Value, readout.MaximumMessages, readout.NewestMessage,
            readout.NewestAcknowledgedMessage, readout.NewMessagesAvailable, readout.Flags, esiNote, readout.Read,
            readout.Messages, readout.Errors);
#else
        throw TwinCatNotBuilt.Exception();
#endif
    }
}
