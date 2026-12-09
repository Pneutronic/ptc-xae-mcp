using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Finds the .splcproj of a Safety project that is nested in the TwinCAT project, which is not a top-level
/// project of the DTE solution. The .tsproj names it in one of two ways: <c>&lt;Safety&gt;&lt;Project File="X.xti"/&gt;</c>
/// (the project kept in its own .xti) or <c>&lt;Safety&gt;&lt;Project PrjFilePath="X\X.splcproj" …&gt;</c> (written inline,
/// as the XAE 4026 does for a newly added TwinSAFE project). COM-free so it is unit-tested on disk layouts.
/// </summary>
internal static class SafetyProjectLocator
{
    public static string? Find(string tsprojPath)
    {
        try
        {
            string dir = Path.GetDirectoryName(tsprojPath)!;
            var doc = XDocument.Load(tsprojPath);
            var projects = doc.Descendants().Where(e => e.Name.LocalName == "Safety")
                .SelectMany(s => s.Elements().Where(p => p.Name.LocalName == "Project"))
                .ToList();
            if (projects.Count == 0) return null;

            // 0. Inline project: PrjFilePath names the .splcproj itself, relative to the .tsproj.
            foreach (var p in projects)
            {
                string? prj = (string?)p.Attribute("PrjFilePath");
                if (string.IsNullOrWhiteSpace(prj)) continue;
                string candidate = Path.GetFullPath(Path.Combine(dir, prj.Replace('\\', Path.DirectorySeparatorChar)));
                if (File.Exists(candidate)) return candidate;
            }

            var entries = projects
                .Select(p => (string?)p.Attribute("File"))
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f!.Replace('\\', Path.DirectorySeparatorChar))
                .ToList();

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
