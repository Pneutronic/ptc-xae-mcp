using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using PtcXaeMcp.WinForms.TwinCat.HostSelection;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// twincat_add_tmc_file: enters an existing .tmc file as <c>AdditionalTmcFile</c> of the .tsproj, so its types keep their
/// GUIDs and events. Every refusal comes before the XAE or a file is touched.
/// </summary>
internal sealed class TmcFileCoordinator(ITwinCatSession session)
{
    // TwinCAT's elementary and array types: the same GUID in every project.
    private const string ElementaryGuidPrefix = "{18071995-";

    public string Add(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "[Error] path is required: an existing .tmc file. Nothing was changed.";
        string source;
        List<TypeSystemType> declared;
        try
        {
            source = Path.GetFullPath(path.Trim());
            if (!Path.GetExtension(source).Equals(TmcFile.Extension, StringComparison.OrdinalIgnoreCase))
                return $"[Error] '{source}' is not a .tmc file. Nothing was changed.";
            var info = new FileInfo(source);
            if (!info.Exists) return $"[Error] '{source}' does not exist. Nothing was changed.";
            if (info.Length > TmcFile.MaxSizeBytes) return $"[Error] '{source}' is too large for a .tmc file. Nothing was changed.";

            var root = XDocument.Load(source).Root;
            if (root is null || root.Name.LocalName != "TcModuleClass")
                return $"[Error] '{source}' is not a TwinCAT module description (no TcModuleClass root). Nothing was changed.";
            declared = root.Elements().Where(e => e.Name.LocalName == "DataTypes").Elements()
                .Where(e => e.Name.LocalName == "DataType")
                .Where(e => !e.Elements().Any(n => n.Name.LocalName == "Name" && (string?)n.Attribute("AutoDeleteType") == "true"))
                .Select(e => GlobalDataTypeXml.Parse(e.ToString(SaveOptions.DisableFormatting)))
                .OfType<TypeSystemType>()
                .Where(t => !t.BuiltIn && !t.Guid.StartsWith(ElementaryGuidPrefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"[Error] '{path}' cannot be read as a .tmc file: {ex.Message} Nothing was changed.";
        }
        if (declared.Count == 0) return $"[Error] '{source}' declares no data type or event class. Nothing was changed.";

        var error = SessionGuards.RequireOpenSolution(session);
        if (error is not null) return error;

        string tsproj, target, file, name = Path.GetFileNameWithoutExtension(source);
        bool copy;
        IReadOnlyList<TsprojTmcEntry> entries;
        List<TypeSystemType> present;
        try
        {
            string? found = TsprojLocator.FindForSolution(session.ActiveSolutionPath());
            if (found is null)
                return "[Error] The open solution has no single .tsproj (a stand-alone PLC project, or several TwinCAT projects). Nothing was changed.";
            tsproj = found;
            string folder = Path.GetDirectoryName(tsproj)!;

            string relative = Path.GetRelativePath(folder, source);
            bool inside = !Path.IsPathRooted(relative) && relative != ".." &&
                          !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            file = inside ? relative : Path.GetFileName(source);
            target = Path.Combine(folder, file);
            entries = TsprojTmcFiles.Read(File.ReadAllText(tsproj));

            var same = entries.FirstOrDefault(e => Resolves(folder, e.File, source))
                       ?? entries.FirstOrDefault(e => Resolves(folder, e.File, target) && File.Exists(target) && SameBytes(source, target));
            if (same is not null)
            {
                var (shown, missing) = ReadBack(declared);
                return missing.Count == 0
                    ? $"Already entered: '{same.File}' (AdditionalTmcFile '{same.Name}') in {tsproj}. Nothing was changed. {Describe(shown)}"
                    : $"[Error] '{same.File}' is entered in {tsproj}, but the type system does not show: {Join(missing.Select(t => t.Label))}. " +
                      "Nothing was changed; close and reopen the solution and check the XAE's error list.";
            }

            var sameName = entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (sameName is not null)
                return $"[Error] {tsproj} already has an AdditionalTmcFile '{sameName.Name}' for another file ('{sameName.File}'). Nothing was changed.";

            copy = !inside && !File.Exists(target);
            if (!inside && File.Exists(target) && !SameBytes(source, target))
                return $"[Error] '{source}' is outside the project folder and '{target}' already exists with other content; it is not " +
                       "overwritten. Rename one of the files. Nothing was changed.";

            present = session.ReadTypeSystemXml().Select(x => GlobalDataTypeXml.Parse(x)).OfType<TypeSystemType>().ToList();
        }
        catch (Exception ex) { return McpErrors.EnsureError(ComCall.Describe(ex)) + " Nothing was changed."; }

        var collisions = Collisions(declared, present);
        if (collisions.Count > 0)
            return $"[Error] '{source}' cannot be added: " + string.Join("; ", collisions.Take(10)) +
                   (collisions.Count > 10 ? $"; and {(collisions.Count - 10).ToString(CultureInfo.InvariantCulture)} more" : "") +
                   ". Nothing was changed.";

        error = SessionGuards.EnsureOfflineForWrite(session);
        if (error is not null) return error;

        try
        {
            if (copy) File.Copy(source, target, overwrite: false);
            session.AddTypeSystemTmcFile(tsproj, name, file);
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.Describe(ex)) + $" '{file}' was not added to {tsproj}." + RemoveCopy(copy, tsproj, target, file);
        }

        var lines = new List<string>();
        string copied = copy ? $"Copied '{source}' to '{target}' (the .tsproj refers to the copy; the original is not used). "
            : !string.Equals(source, target, StringComparison.OrdinalIgnoreCase) ? $"'{target}' already holds the same content and is used. "
            : "";
        try
        {
            var (shown, missing) = ReadBack(declared);
            if (missing.Count > 0)
                return $"[Error] {copied}'{file}' is entered in {tsproj} and the solution was reopened, but the type system does not show: " +
                       $"{Join(missing.Select(t => t.Label))}. The .tsproj keeps the entry; to remove it, close the solution and delete the " +
                       $"AdditionalTmcFile '{name}' line. Check the XAE's error list.";
            lines.Add($"{copied}Added '{file}' as AdditionalTmcFile '{name}' to {tsproj}; the solution was saved, closed and reopened. {Describe(shown)}");
        }
        catch (Exception ex)
        {
            return McpErrors.EnsureError(ComCall.Describe(ex)) + $" {copied}'{file}' is entered in {tsproj} and the solution was reopened, " +
                   "but the types could not be read back: check with twincat_event_class_read.";
        }
        if (declared.Any(t => t.IsEventClass))
            lines.Add("TC_EVENT_CLASSES of a PLC picks the classes up at its next build.");
        return string.Join(Environment.NewLine, lines);
    }

    // A function block is often named like its event class; that pair is no collision, nor is any other PLC type.
    private static List<string> Collisions(IReadOnlyList<TypeSystemType> declared, IReadOnlyList<TypeSystemType> present)
    {
        var lines = new List<string>();
        foreach (var t in declared)
        {
            foreach (var p in present)
            {
                if (t.Guid.Length > 0 && string.Equals(p.Guid, t.Guid, StringComparison.OrdinalIgnoreCase))
                {
                    // A dependency two .tmc files both carry is one type; an event class is never entered twice.
                    bool sharedType = !t.IsEventClass && !p.Persistent && string.Equals(p.Name, t.Name, StringComparison.OrdinalIgnoreCase)
                                      && GlobalDataTypeXml.SameDefinition(p.DataTypeXml, t.DataTypeXml);
                    if (!sharedType) lines.Add($"{t.Label} has the GUID of {p.Label} from {p.Origin}");
                }
                else if (string.Equals(p.Name, t.Name, StringComparison.OrdinalIgnoreCase)
                         && !(t.IsEventClass && p.Kind == GlobalDataTypeXml.KindFunctionBlock)
                         && !(p.IsEventClass && t.Kind == GlobalDataTypeXml.KindFunctionBlock)
                         && ((t.IsEventClass && p.IsEventClass) || p.Persistent))
                    lines.Add($"{t.Label} has the name of {p.Label} from {p.Origin}");
            }
        }
        return lines.Distinct().ToList();
    }

    // The declared types as the type system has them now: by GUID, else by name.
    private (List<TypeSystemType> Shown, List<TypeSystemType> Missing) ReadBack(IReadOnlyList<TypeSystemType> declared)
    {
        var present = session.ReadTypeSystemXml().Select(x => GlobalDataTypeXml.Parse(x)).OfType<TypeSystemType>().ToList();
        var shown = new List<TypeSystemType>();
        var missing = new List<TypeSystemType>();
        foreach (var t in declared)
        {
            var now = present.FirstOrDefault(p => t.Guid.Length > 0
                ? string.Equals(p.Guid, t.Guid, StringComparison.OrdinalIgnoreCase)
                : string.Equals(p.Name, t.Name, StringComparison.OrdinalIgnoreCase));
            if (now is null) missing.Add(t);
            else shown.Add(now);
        }
        return (shown, missing);
    }

    private static string Describe(IReadOnlyList<TypeSystemType> types)
    {
        var classes = types.Where(t => t.IsEventClass)
            .Select(t => $"{t.Name} {t.Guid} ({(EventClassXml.Parse(t.DataTypeXml)?.Events.Count ?? 0).ToString(CultureInfo.InvariantCulture)} event(s))")
            .ToList();
        var others = types.Where(t => !t.IsEventClass).Select(t => t.Label).ToList();
        return "Read back from the type system: " +
               (classes.Count > 0 ? $"event classes {Join(classes)}" : "no event class") +
               (others.Count > 0 ? $"; other types {Join(others.Take(20))}" + (others.Count > 20 ? " …" : "") : "") + ".";
    }

    // Removes the copy made for a failed add, unless the .tsproj refers to it after all.
    private static string RemoveCopy(bool copied, string tsproj, string target, string file)
    {
        if (!copied || !File.Exists(target)) return "";
        try
        {
            if (TsprojTmcFiles.Read(File.ReadAllText(tsproj)).Any(e => string.Equals(e.File, file, StringComparison.OrdinalIgnoreCase)))
                return $" It does refer to '{target}' now; check it.";
            File.Delete(target);
            return "";
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return $" The copy '{target}' was left behind.";
        }
    }

    private static bool Resolves(string folder, string entry, string full)
    {
        try { return entry.Length > 0 && string.Equals(Path.GetFullPath(Path.Combine(folder, entry)), full, StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static bool SameBytes(string a, string b) =>
        new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    private static string Join(IEnumerable<string> items) => string.Join(", ", items);
}
