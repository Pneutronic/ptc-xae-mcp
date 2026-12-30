using System.Text.Json;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// The forces this host set, on disk before they are set. A host that dies cannot release anything; the next start reads
/// this file and reports what may still be forced. A file that cannot be read counts as an unknown leftover.
/// </summary>
internal sealed class IoForceJournal(string path)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ptc-xae-mcp", "io-force-journal.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string FilePath { get; } = path;

    /// <summary>The entries of the last run; <paramref name="error"/> when the file exists but cannot be read.</summary>
    public IReadOnlyList<IoForceEntry> Load(out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(FilePath)) return [];
            var entries = JsonSerializer.Deserialize<List<IoForceEntry>>(File.ReadAllText(FilePath), Options);
            if (entries is not null && entries.All(e => e is { Path.Length: > 0, Target: not null })) return entries;
            error = "the file has no valid entries";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = ex.Message;
        }
        return [];
    }

    /// <summary>Replaces the file and flushes it to the disk. Throws when that fails: the caller must not force then.</summary>
    public void Save(IReadOnlyCollection<IoForceEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, entries, Options);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, FilePath, overwrite: true);
    }
}
