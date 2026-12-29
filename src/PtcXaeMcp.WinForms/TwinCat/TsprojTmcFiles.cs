using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>One <c>AdditionalTmcFile</c> of a .tsproj: <c>File</c> is resolved against the .tsproj folder.</summary>
internal sealed record TsprojTmcEntry(string Name, string File);

/// <summary>
/// The <c>TcSmProject/Project/System/TypeSystem/AdditionalTmcFile</c> entries of a .tsproj (TypeSystem is the last child of
/// System). Entries are added as text, so the rest of the file keeps its formatting.
/// </summary>
internal static class TsprojTmcFiles
{
    public static IReadOnlyList<TsprojTmcEntry> Read(string tsproj) =>
        XDocument.Parse(tsproj).Root?.Element("Project")?.Element("System")?.Element("TypeSystem")?
            .Elements("AdditionalTmcFile")
            .Select(e => new TsprojTmcEntry((string?)e.Attribute("Name") ?? string.Empty, (string?)e.Attribute("File") ?? string.Empty))
            .ToList() ?? [];

    /// <summary><paramref name="tsproj"/> with the entry appended; throws when the project has no place for it.</summary>
    public static string Add(string tsproj, string name, string file)
    {
        var doc = XDocument.Parse(tsproj, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        var system = doc.Root?.Element("Project")?.Element("System")
            ?? throw new InvalidOperationException("The .tsproj has no TcSmProject/Project/System element.");
        string newline = tsproj.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string entry = $"<AdditionalTmcFile Name=\"{SecurityElement.Escape(name)}\" File=\"{SecurityElement.Escape(file)}\"/>";

        var typeSystem = system.Element("TypeSystem");
        var host = typeSystem ?? system;
        var (start, closeStart) = Locate(tsproj, host);
        string indent = IndentOf(tsproj, start);

        if (closeStart < 0) // <TypeSystem/> or <System/>
        {
            if (typeSystem is null) throw new InvalidOperationException("The .tsproj <System/> element is empty.");
            int end = tsproj.IndexOf('>', start) + 1;
            return tsproj[..start] + $"<TypeSystem>{newline}{indent}\t{entry}{newline}{indent}</TypeSystem>" + tsproj[end..];
        }

        // Before the closing tag, on lines of their own.
        int at = closeStart;
        while (at > 0 && tsproj[at - 1] is ' ' or '\t') at--;
        string lead = at > 0 && tsproj[at - 1] == '\n' ? string.Empty : newline;
        string block = typeSystem is null
            ? $"{indent}\t<TypeSystem>{newline}{indent}\t\t{entry}{newline}{indent}\t</TypeSystem>{newline}"
            : $"{indent}\t{entry}{newline}";
        return tsproj[..at] + lead + block + indent + tsproj[closeStart..];
    }

    // Where the element starts and where its closing tag starts (-1 for an empty-element tag).
    private static (int Start, int CloseStart) Locate(string xml, XElement element)
    {
        var info = (IXmlLineInfo)element;
        int lineStart = 0;
        for (int line = 1; line < info.LineNumber; line++) lineStart = xml.IndexOf('\n', lineStart) + 1;
        int start = lineStart + info.LinePosition - 2; // LinePosition points at the name, after '<'
        int gt = xml.IndexOf('>', start);
        if (xml[gt - 1] == '/') return (start, -1);

        var tags = new Regex($@"<(/?){element.Name.LocalName}(?=[\s/>])[^>]*?(/?)>", RegexOptions.CultureInvariant);
        int depth = 0;
        for (var m = tags.Match(xml, start); m.Success; m = m.NextMatch())
        {
            if (m.Groups[1].Value == "/") depth--;
            else if (m.Groups[2].Value != "/") depth++;
            if (depth == 0) return (start, m.Index);
        }
        throw new InvalidOperationException($"The .tsproj <{element.Name.LocalName}> element is not closed.");
    }

    private static string IndentOf(string xml, int index)
    {
        int line = index;
        while (line > 0 && xml[line - 1] != '\n') line--;
        int end = line;
        while (end < xml.Length && xml[end] is ' ' or '\t') end++;
        return xml[line..end];
    }

    /// <summary>
    /// Rewrites the saved .tsproj while the solution is closed: <paramref name="edit"/> and the XML check run first, then
    /// <paramref name="close"/> (must throw when the solution stays open), the write (the BOM stays as it was) and
    /// <paramref name="open"/>. When the reopen fails, the previous file is restored and the solution opened again.
    /// </summary>
    public static void RewriteClosed(string path, Func<string, string> edit, Action close, Action open)
    {
        byte[] original = File.ReadAllBytes(path);
        bool bom = original.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string next = edit(File.ReadAllText(path));
        _ = XDocument.Parse(next);

        close();
        try
        {
            File.WriteAllText(path, next, new UTF8Encoding(bom));
            open();
        }
        catch (Exception ex)
        {
            try { close(); }
            catch (Exception) { /* nothing open, or it does not close: the file is restored either way */ }
            File.WriteAllBytes(path, original);
            try { open(); }
            catch (Exception again)
            {
                throw new InvalidOperationException(
                    $"Reopening with the changed .tsproj failed ({ex.Message}). The previous .tsproj was restored, but opening the " +
                    $"solution again failed too ({again.Message}) — open it with twincat_open_project.", ex);
            }
            throw new InvalidOperationException(
                $"Reopening with the changed .tsproj failed ({ex.Message}). The previous .tsproj was restored and the solution reopened.", ex);
        }
    }
}
