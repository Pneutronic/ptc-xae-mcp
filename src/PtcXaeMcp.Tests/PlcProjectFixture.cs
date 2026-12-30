namespace PtcXaeMcp.Tests;

/// <summary>A solution on disk with one PLC project "PLC": .sln, .tsproj, .plcproj and the PLC files a test adds.</summary>
internal sealed class PlcProjectFixture : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("plcfixture").FullName;
    private readonly List<string> _files = [];

    public string Solution => Path.Combine(_root, "S.sln");

    public PlcProjectFixture()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Tc", "PLC"));
        File.WriteAllText(Solution,
            "Project(\"{B1E792BE-AA5F-4E3C-8C82-674BF9C0715B}\") = \"Tc\", \"Tc\\Tc.tsproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n");
        File.WriteAllText(Path.Combine(_root, "Tc", "Tc.tsproj"),
            "<TcSmProject><Project><Plc><Project Name=\"PLC\" PrjFilePath=\"PLC\\PLC.plcproj\"/></Plc></Project></TcSmProject>");
        WriteProject();
    }

    public void Add(string fileName, string content)
    {
        File.WriteAllText(Path.Combine(_root, "Tc", "PLC", fileName), content);
        _files.Add(fileName);
        WriteProject();
    }

    public void AddTaskObject(string name, string cycleTimeUs, string? priority)
    {
        string prio = priority is null ? "" : $"<Priority>{priority}</Priority>";
        Add($"{name}.TcTTO", $"<TcPlcObject><Task Name=\"{name}\"><CycleTime>{cycleTimeUs}</CycleTime>{prio}</Task></TcPlcObject>");
    }

    public void AddGvl(string name, string declaration) =>
        Add($"{name}.TcGVL", $"<TcPlcObject><GVL Name=\"{name}\"><Declaration><![CDATA[{declaration}]]></Declaration></GVL></TcPlcObject>");

    private void WriteProject() => File.WriteAllText(Path.Combine(_root, "Tc", "PLC", "PLC.plcproj"),
        "<Project><ItemGroup>" + string.Concat(_files.Select(f => $"<Compile Include=\"{f}\"/>")) + "</ItemGroup></Project>");

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
