using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Finds the .splcproj of a Safety project that is nested in the TwinCAT project (<c>&lt;Safety&gt;&lt;Project File="X.xti"/&gt;</c>
/// in the .tsproj), which is not a top-level project of the DTE solution. COM-free so it is unit-tested on disk layouts.
/// </summary>
internal static class SafetyProjectLocator
{
    public static string? Find(string tsprojPath)
    {
        try
        {
            string dir = Path.GetDirectoryName(tsprojPath)!;
            var doc = XDocument.Load(tsprojPath);
            var entries = doc.Descendants().Where(e => e.Name.LocalName == "Safety")
                .SelectMany(s => s.Elements().Where(p => p.Name.LocalName == "Project"))
                .Select(p => (string?)p.Attribute("File"))
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f!.Replace('\\', Path.DirectorySeparatorChar))
                .ToList();
            if (entries.Count == 0) return null;

            foreach (string entry in entries)
            {
                string xti = Path.GetFullPath(Path.Combine(dir, entry));
                string stem = Path.GetFileNameWithoutExtension(xti);

                // 1. The .xti names the .splcproj itself.
                if (File.Exists(xti))
                {
                    string text = File.ReadAllText(xti);
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[^""<>|*?\r\n]+\.splcproj", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    {
                        string candidate = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(xti)!, m.Value.Trim().Replace('\\', Path.DirectorySeparatorChar)));
                        if (File.Exists(candidate)) return candidate;
                    }
                }

                // 2. By convention <Name>/<Name>.splcproj next to the .xti, else any .splcproj below it.
                string conventional = Path.Combine(Path.GetDirectoryName(xti)!, stem, stem + ".splcproj");
                if (File.Exists(conventional)) return conventional;
            }

            string? first = Directory.EnumerateFiles(dir, "*.splcproj", SearchOption.AllDirectories)
                .Where(f => f.IndexOf(Path.DirectorySeparatorChar + "_Boot", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            return first;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }
}
