namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>Reads every entry of an interop collection that exposes a count, an indexer and IEnumerable.</summary>
internal static class ComCollection
{
    // ITcLoggedEventCollection / ITcAlarmCollection are managed interop types: an indexer (DefaultMember "Item")
    // plus IEnumerable<T>. A late-bound coll.Item[i] does not bind to a C# indexer and failed for every entry, so
    // the lists came back empty next to a correct Count (#149). Enumerate them; the typed indexer is the fallback
    // (0-based, then 1-based) for a proxy whose enumerator fails.
    public static List<object> Read(System.Collections.IEnumerable coll, Func<int, object?> at, int count)
    {
        var items = new List<object>();
        if (count <= 0) return items;
        try
        {
            foreach (object? o in coll)
                if (o is not null) items.Add(o);
        }
        catch (Exception ex) when (ComCall.NotBusy(ex)) { items.Clear(); }
        if (items.Count > 0) return items;

        for (int start = 0; start <= 1 && items.Count == 0; start++)
        {
            for (int i = start; i < count + start; i++)
            {
                object? item;
                try { item = at(i); }
                catch (Exception ex) when (ComCall.NotBusy(ex)) { if (i == start) break; continue; }
                if (item is not null) items.Add(item);
            }
        }
        return items;
    }
}
