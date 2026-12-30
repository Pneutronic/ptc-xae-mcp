using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

// Issue #169: a measurement project whose root is a recording (.svdx) refuses StartRecord() without an exception.
// The root's file name, or else the items listed in the .tcmproj, show that before the call.
internal static class ScopeRecordedRoot
{
    private const string Recording = ".svdx";
    private const string Configuration = ".tcscopex";

    /// <summary>
    /// The .svdx file name when the scope root is a recording, otherwise null (also when nothing tells).
    /// A project that holds a configuration and keeps recordings beside it is not one.
    /// </summary>
    public static string? Find(string? rootFile, string? rootName, string? projectFile)
    {
        foreach (string? candidate in new[] { rootFile, rootName })
        {
            if (candidate is null) continue;
            if (candidate.EndsWith(Recording, StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(candidate);
            if (candidate.EndsWith(Configuration, StringComparison.OrdinalIgnoreCase)) return null;
        }

        if (string.IsNullOrEmpty(projectFile) || !File.Exists(projectFile)) return null;
        List<string> items;
        try
        {
            items = XDocument.Load(projectFile).Descendants()
                .Select(e => (string?)e.Attribute("Include"))
                .OfType<string>()
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException) { return null; }

        if (items.Any(i => i.EndsWith(Configuration, StringComparison.OrdinalIgnoreCase))) return null;
        string? svdx = items.FirstOrDefault(i => i.EndsWith(Recording, StringComparison.OrdinalIgnoreCase));
        return svdx is null ? null : Path.GetFileName(svdx);
    }
}
