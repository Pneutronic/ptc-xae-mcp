namespace PtcXaeMcp.WinForms.TwinCat;

// An export that writes to a fixed path proves nothing by the file being there: an earlier export may have left it.
internal readonly record struct FileStamp(DateTime LastWriteUtc, long Length)
{
    /// <summary>The stamp of the file at <paramref name="path"/>; null when there is none.</summary>
    public static FileStamp? Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : null;
    }

    /// <summary>
    /// Throws unless the call that just returned wrote <paramref name="path"/>: the file is new, or differs from
    /// <paramref name="before"/>.
    /// </summary>
    public static void RequireWritten(string path, FileStamp? before, string method)
    {
        FileStamp? now = Of(path);
        if (now is null)
            throw new InvalidOperationException($"{method} claimed success but output file not found: {path}");
        if (now == before)
            throw new InvalidOperationException(
                $"{method} returned but did not write {path}: the file there is from an earlier export. " +
                "twincat_get_error_list shows the reason the XAE gave, if it gave one.");
    }
}
