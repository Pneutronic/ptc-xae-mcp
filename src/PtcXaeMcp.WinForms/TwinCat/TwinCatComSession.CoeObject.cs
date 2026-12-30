namespace PtcXaeMcp.WinForms.TwinCat;

internal sealed partial class TwinCatComSession
{
    // Generic live CoE read (#117). Tree access only for the device XML (identity, ADS address, ESI file); the ADS reads and
    // the decoding are CoeObjectReader. A missing ESI costs only the sizes/types: the object is then read with a large buffer.
    public CoeObjectReadResult ReadCoeObject(string treePath, int index, IReadOnlyList<int>? subIndexes, int timeoutMs)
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

        string indexHex = index.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
        IReadOnlyList<CoeSubIndex> known = [];
        string? esiNote = null;
        string? esiPath = EsiLocator.LocateFromXml(xml);
        if (esiPath is null && EsiLocator.FindEsiDirectory() is { } esiDir)
            esiPath = EsiLocator.FindEsiFile(esiDir, vendorId, productCode);
        if (esiPath is null)
            esiNote = "no ESI file found: sizes and data types unknown, values are raw hex only";
        else
        {
            try
            {
                var (dict, _) = EsiDictionaryParser.Parse(treePath, slaveType, LoadEsiDocument(esiPath), productCode, revisionNo, indexHex);
                var obj = dict.Objects.FirstOrDefault(o => string.Equals(o.Index, indexHex, StringComparison.OrdinalIgnoreCase));
                if (obj is not null) known = obj.SubIndexes;
                else esiNote = $"the ESI does not declare object {indexHex}: sizes and data types unknown, values are raw hex only";
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ComCall.NotBusy(ex))
            {
                esiNote = $"the ESI could not be read ({ex.Message}): values are raw hex only";
            }
        }

#if TWINCAT
        using var client = new AdsRawClient(netId, port.Value, timeoutMs);
        var values = new CoeObjectReader(new RetryOnTimeoutReader(client), $"{netId}:{port}").Read(index, known, subIndexes);
        return new CoeObjectReadResult(treePath, slaveType, netId, port.Value, "0x" + indexHex, esiNote, values);
#else
        throw TwinCatNotBuilt.Exception();
#endif
    }
}
