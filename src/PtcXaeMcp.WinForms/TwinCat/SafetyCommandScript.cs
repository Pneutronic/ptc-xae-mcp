using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PtcXaeMcp.WinForms.TwinCat;

internal enum SafetyCommandKind
{
    /// <summary><c>&lt;type&gt; &lt;instance&gt; &lt;network&gt;</c>: a new function block in an existing network.</summary>
    AddFunctionBlock,

    /// <summary><c>&lt;fb&gt;-&gt;&lt;port&gt; = &lt;variable&gt;</c>: a variable on an input or output port.</summary>
    AssignVariable,
}

/// <summary>One statement of a command script. <paramref name="Number"/> counts from 1.</summary>
internal sealed record SafetyCommand(
    int Number,
    string Text,
    SafetyCommandKind Kind,
    string FbType,       // AddFunctionBlock only
    string Instance,     // the function block's instance name (both kinds)
    string Network,      // AddFunctionBlock only: the network's networkName
    string Port,         // AssignVariable only
    string Variable);    // AssignVariable only

internal sealed record SafetyCommandParseResult(IReadOnlyList<SafetyCommand> Commands, IReadOnlyList<string> Errors);

/// <summary>
/// The statements the command line of the graphical TwinSAFE group editor accepts, as far as this server sends them:
/// creating a function block and assigning a variable to a port. Statements end with <c>;</c>. The editor runs a text
/// in one transaction and gives no reason when it rejects it, so everything that can be known beforehand is checked
/// here against the group file (<see cref="Preflight"/>), and the result is read back from the saved file
/// (<see cref="Verify"/>). COM-free.
/// </summary>
internal static partial class SafetyCommandScript
{
    public const int MaxStatements = 1000;

    /// <summary>The function block types the editor's command line creates (case-sensitive, as the editor matches them).</summary>
    public static readonly IReadOnlyList<string> FunctionBlockTypes =
    [
        "safeAnd", "safeOr", "safeXor", "safeEstop", "safeMon", "safeOpmode", "safeTwohand", "safeDecouple", "safeEdm",
        "safeMuting", "safeRs", "safeSr", "safeTon", "safeTon2", "safeTof", "safeConnShutdown",
        "safeAdd", "safeSub", "safeMul", "safeDiv", "safeCompare", "safeCounter", "safeLimit", "safeScaling",
        "safeSpeed", "safeCamMonitor", "safeLoadSensing", "safeViolationCNT", "safeSLI", "safeSLI2", "safeEnvelope",
        "safeSLP", "safeSBT",
    ];

    private const string Identifier = "[a-zA-Z_][a-zA-Z0-9_]*";

    [GeneratedRegex(@"^(?<type>[a-zA-Z0-9]+)\s+(?<instance>" + Identifier + @")\s+(?<network>" + Identifier + ")$", RegexOptions.CultureInvariant)]
    private static partial Regex AddFunctionBlockPattern();

    [GeneratedRegex("^(?<fb>" + Identifier + ")->(?<port>" + Identifier + @")\s*=\s*(?<variable>" + Identifier + ")$", RegexOptions.CultureInvariant)]
    private static partial Regex AssignVariablePattern();

    [GeneratedRegex("^" + Identifier + "->" + Identifier + @"\s*=\s*" + Identifier + "->" + Identifier + "$", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectPortsPattern();

    [GeneratedRegex(@"^[a-zA-Z0-9]+\s+" + Identifier + "$", RegexOptions.CultureInvariant)]
    private static partial Regex SelectPattern();

    /// <summary>Splits <paramref name="text"/> at <c>;</c> and classifies every statement. Never throws.</summary>
    public static SafetyCommandParseResult Parse(string? text)
    {
        var commands = new List<SafetyCommand>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add("commands is empty.");
            return new SafetyCommandParseResult(commands, errors);
        }

        int number = 0;
        foreach (string raw in text.Split(';'))
        {
            string statement = raw.Trim();
            if (statement.Length == 0) continue;
            number++;
            if (number > MaxStatements)
            {
                errors.Add(string.Create(CultureInfo.InvariantCulture,
                    $"more than {MaxStatements} statements; send the script in several calls."));
                break;
            }

            // The editor does not accept a line break inside a statement; one after ';' is trimmed above.
            if (statement.Contains('\n') || statement.Contains('\r'))
            {
                errors.Add(Problem(number, statement, "a statement must be on one line and end with ';'"));
                continue;
            }

            Match add = AddFunctionBlockPattern().Match(statement);
            if (add.Success)
            {
                commands.Add(new SafetyCommand(number, statement, SafetyCommandKind.AddFunctionBlock,
                    add.Groups["type"].Value, add.Groups["instance"].Value, add.Groups["network"].Value, string.Empty, string.Empty));
                continue;
            }

            Match assign = AssignVariablePattern().Match(statement);
            if (assign.Success)
            {
                commands.Add(new SafetyCommand(number, statement, SafetyCommandKind.AssignVariable,
                    string.Empty, assign.Groups["fb"].Value, string.Empty, assign.Groups["port"].Value, assign.Groups["variable"].Value));
                continue;
            }

            if (ConnectPortsPattern().IsMatch(statement))
                errors.Add(Problem(number, statement,
                    "connecting two function blocks directly is not sent by this tool; assign a variable to both ports or draw the connection in the editor"));
            else if (SelectPattern().IsMatch(statement))
                errors.Add(Problem(number, statement,
                    "'<type> <instance>' only selects a block in the editor; to create one name the network too: '<type> <instance> <network>'"));
            else
                errors.Add(Problem(number, statement,
                    "not a statement; expected '<type> <instance> <network>' or '<fb>-><port> = <variable>'"));
        }

        if (commands.Count == 0 && errors.Count == 0)
            errors.Add("commands holds no statement.");
        return new SafetyCommandParseResult(commands, errors);
    }

    /// <summary>
    /// Everything the group file can tell before the editor is asked: unknown type, missing or ambiguous network, a
    /// taken instance name, an unknown block or port, a port that already carries a variable. The ports of a block the
    /// script itself creates are not known here; the editor decides those.
    /// </summary>
    public static IReadOnlyList<string> Preflight(IReadOnlyList<SafetyCommand> commands, SafetySalModel model)
    {
        var problems = new List<string>();
        var created = new HashSet<string>(StringComparer.Ordinal);
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);   // "<fb>-><port>" -> variable, within the script

        foreach (SafetyCommand c in commands)
        {
            if (c.Kind == SafetyCommandKind.AddFunctionBlock)
            {
                if (!FunctionBlockTypes.Contains(c.FbType, StringComparer.Ordinal))
                {
                    string? near = FunctionBlockTypes.FirstOrDefault(t => string.Equals(t, c.FbType, StringComparison.OrdinalIgnoreCase));
                    problems.Add(Problem(c, near is null
                        ? $"'{c.FbType}' is not a function block type of the command line (user function blocks are placed in the editor). Types: {string.Join(", ", FunctionBlockTypes)}"
                        : $"'{c.FbType}' is not a function block type; did you mean '{near}'? (case-sensitive)"));
                }

                int networks = model.Networks.Count(n => string.Equals(n.NetworkName, c.Network, StringComparison.Ordinal));
                if (networks == 0)
                    problems.Add(Problem(c, $"the group has no network '{c.Network}' (networks: {Join(model.Networks.Select(n => n.NetworkName))}); create it in the editor first"));
                else if (networks > 1)
                    problems.Add(Problem(c, $"{networks.ToString(CultureInfo.InvariantCulture)} networks are named '{c.Network}'; the editor needs a unique name"));

                if (model.FunctionBlocks.Any(f => string.Equals(f.InstanceName, c.Instance, StringComparison.Ordinal)) || !created.Add(c.Instance))
                    problems.Add(Problem(c, $"a function block '{c.Instance}' already exists; instance names are unique in a group"));
                continue;
            }

            string key = c.Instance + "->" + c.Port;
            if (assigned.TryGetValue(key, out string? earlier))
                problems.Add(Problem(c, $"the script already assigns '{earlier}' to {key}"));
            else
                assigned[key] = c.Variable;

            var blocks = model.FunctionBlocks.Where(f => string.Equals(f.InstanceName, c.Instance, StringComparison.Ordinal)).ToList();
            if (blocks.Count == 0)
            {
                if (!created.Contains(c.Instance))
                    problems.Add(Problem(c, $"the group has no function block '{c.Instance}' and the script does not create it before this statement"));
                continue;
            }
            if (blocks.Count > 1)
            {
                problems.Add(Problem(c, $"{blocks.Count.ToString(CultureInfo.InvariantCulture)} function blocks are named '{c.Instance}'; the editor needs a unique instance name"));
                continue;
            }

            SalGroupBlock block = blocks[0];
            if (!block.Ports.Contains(c.Port, StringComparer.Ordinal))
            {
                problems.Add(Problem(c, $"'{c.Instance}' has no port '{c.Port}' (ports: {Join(block.Ports)})"));
                continue;
            }
            if (model.PortVariables.TryGetValue(block.Moniker(c.Port), out var existing) && existing.Count > 0)
                problems.Add(Problem(c, existing.Contains(c.Variable, StringComparer.Ordinal)
                    ? $"'{c.Variable}' is already assigned to {key}"
                    : $"{key} already carries '{string.Join("', '", existing)}'; remove that assignment in the editor first"));
        }
        return problems;
    }

    /// <summary>Compares every statement with the group file as saved. An empty list means all of them are in the file.</summary>
    public static IReadOnlyList<string> Verify(IReadOnlyList<SafetyCommand> commands, SafetySalModel saved)
    {
        var mismatches = new List<string>();
        foreach (SafetyCommand c in commands)
        {
            var blocks = saved.FunctionBlocks.Where(f => string.Equals(f.InstanceName, c.Instance, StringComparison.Ordinal)).ToList();
            if (blocks.Count != 1)
            {
                mismatches.Add(Problem(c, blocks.Count == 0
                    ? $"the saved group has no function block '{c.Instance}'"
                    : $"the saved group has {blocks.Count.ToString(CultureInfo.InvariantCulture)} function blocks '{c.Instance}'"));
                continue;
            }

            SalGroupBlock block = blocks[0];
            if (c.Kind == SafetyCommandKind.AddFunctionBlock)
            {
                if (!string.Equals(block.FunctionName, c.FbType, StringComparison.Ordinal))
                    mismatches.Add(Problem(c, $"'{c.Instance}' is a '{block.FunctionName ?? block.ElementName}' in the saved group"));
                else if (!string.Equals(block.Network.NetworkName, c.Network, StringComparison.Ordinal))
                    mismatches.Add(Problem(c, $"'{c.Instance}' is in network '{block.Network.NetworkName}' in the saved group"));
                continue;
            }

            saved.PortVariables.TryGetValue(block.Moniker(c.Port), out var variables);
            if (variables is null || variables.Count == 0)
                mismatches.Add(Problem(c, $"the saved group has no variable on {c.Instance}->{c.Port}"));
            else if (variables.Count != 1 || !string.Equals(variables[0], c.Variable, StringComparison.Ordinal))
                mismatches.Add(Problem(c, $"the saved group has '{string.Join("', '", variables)}' on {c.Instance}->{c.Port}"));
        }
        return mismatches;
    }

    /// <summary>The script as one text for the editor: one transaction, all statements or none.</summary>
    public static string Join(IReadOnlyList<SafetyCommand> commands)
    {
        var sb = new StringBuilder();
        foreach (SafetyCommand c in commands) sb.Append(c.Text).Append("; ");
        return sb.ToString().TrimEnd();
    }

    private static string Problem(SafetyCommand c, string reason) => Problem(c.Number, c.Text, reason);

    private static string Problem(int number, string text, string reason) =>
        string.Create(CultureInfo.InvariantCulture, $"#{number} '{text}': {reason}");

    private static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        if (list.Count == 0) return "none";
        const int shown = 24;
        return string.Join(", ", list.Take(shown)) +
               (list.Count > shown ? string.Create(CultureInfo.InvariantCulture, $", … ({list.Count} in all)") : string.Empty);
    }
}

internal sealed record SalGroupNetwork(string Name, string NetworkName);

/// <summary>A function block of a group file. <paramref name="Name"/> is the editor's own key (in port monikers), not the instance name.</summary>
internal sealed record SalGroupBlock(
    string InstanceName,
    string Name,
    string? FunctionName,     // "safeEstop" …; null for a user function block
    string ElementName,       // the XML element, e.g. "fBEstop" or "userFunctionBlock"
    SalGroupNetwork Network,
    IReadOnlyList<string> Ports)
{
    /// <summary>The key a variable usage names this block's port by: <c>//&lt;network name&gt;/&lt;block name&gt;/&lt;port&gt;</c>.</summary>
    public string Moniker(string port) => "//" + Network.Name + "/" + Name + "/" + port;
}

/// <summary>
/// What a command script needs from a TwinSAFE group file (<c>.sal</c>): networks, function blocks with their input
/// and output ports, and which variable sits on which port. Variables kept in global variable lists (<c>.sgvl</c>)
/// are not read. COM-free.
/// </summary>
internal sealed record SafetySalModel(
    IReadOnlyList<SalGroupNetwork> Networks,
    IReadOnlyList<SalGroupBlock> FunctionBlocks,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PortVariables,
    IReadOnlyList<string> Variables)
{
    /// <summary>Parses a group file. Throws <see cref="InvalidOperationException"/> when it is not one.</summary>
    public static SafetySalModel Parse(string salXml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(salXml); }
        catch (System.Xml.XmlException ex)
        {
            throw new InvalidOperationException($"The group file is not readable XML: {ex.Message}", ex);
        }
        if (doc.Root is not { } root || !string.Equals(root.Name.LocalName, "safetyApplication", StringComparison.Ordinal))
            throw new InvalidOperationException("The group file has no <safetyApplication> root; it is not a graphical TwinSAFE group.");

        var networks = new List<SalGroupNetwork>();
        var blocks = new List<SalGroupBlock>();
        foreach (XElement net in root.Descendants().Where(e => e.Name.LocalName == "Network"))
        {
            string name = (string?)net.Attribute("name") ?? string.Empty;
            var network = new SalGroupNetwork(name, (string?)net.Attribute("networkName") ?? name);
            networks.Add(network);
            foreach (XElement fb in net.Descendants().Where(e => e.Attribute("instanceName") is not null))
            {
                var ports = fb.Descendants()
                    .Where(p => p.Attribute("portName") is not null && IsSignalPort(p.Name.LocalName))
                    .Select(p => (string)p.Attribute("portName")!)
                    .ToList();
                blocks.Add(new SalGroupBlock(
                    (string)fb.Attribute("instanceName")!,
                    (string?)fb.Attribute("name") ?? string.Empty,
                    (string?)fb.Attribute("functionName"),
                    fb.Name.LocalName,
                    network,
                    ports));
            }
        }

        var portVariables = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var variables = new List<string>();
        foreach (XElement variable in root.Descendants().Where(e => e.Name.LocalName == "variable"))
        {
            string name = (string?)variable.Attribute("name") ?? string.Empty;
            if (name.Length == 0) continue;
            variables.Add(name);
            foreach (XElement moniker in variable.Descendants().Where(e => IsPortMoniker(e.Name.LocalName)))
            {
                string key = (string?)moniker.Attribute("name") ?? string.Empty;
                if (key.Length == 0) continue;
                if (!portVariables.TryGetValue(key, out var list)) portVariables[key] = list = [];
                if (!list.Contains(name, StringComparer.Ordinal)) list.Add(name);
            }
        }

        return new SafetySalModel(networks, blocks,
            portVariables.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal),
            variables);
    }

    // inPort / outPort of a built-in block, metaInPort / metaOutPort of a user function block. Parameter ports take no variable.
    private static bool IsSignalPort(string element) =>
        element is "inPort" or "outPort" or "metaInPort" or "metaOutPort";

    private static bool IsPortMoniker(string element) =>
        element is "inPortMoniker" or "outPortMoniker" or "metaInPortMoniker" or "metaOutPortMoniker";
}
