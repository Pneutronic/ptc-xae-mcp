using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

// Expected-symbol check: several data types of a .tmc may carry one name.
public class CompiledSymbolTypeNamesTests
{
    private const string EventClass = "<DataType><Name>Valve</Name><EventId><Name Id=\"1\">A</Name></EventId></DataType>";

    private static TmcSymbolIndex Index(string dataTypes, string symbols = "") =>
        CompiledSymbolCheck.ReadIndex("x.tmc", DateTime.UnixEpoch,
            "<TcModuleClass><DataTypes>" + dataTypes + "</DataTypes>" + symbols + "</TcModuleClass>");

    [Fact]
    public void An_event_class_alone_is_no_compiled_type()
    {
        CompiledSymbolCheck.Locate("Valve", Index(EventClass)).Should().BeNull();
    }

    [Fact]
    public void Members_of_a_function_block_named_like_an_event_class_are_found()
    {
        var index = Index(EventClass + "<DataType><Name>Valve</Name><SubItem><Name>nState</Name><Type>INT</Type></SubItem></DataType>",
            "<Symbol><Name>MAIN.fbValve</Name><BaseType>Valve</BaseType></Symbol>");

        CompiledSymbolCheck.Locate("MAIN.fbValve.nState", index).Should().Be("member of MAIN.fbValve");
    }

    [Fact]
    public void The_namespace_of_a_reference_picks_the_library_type()
    {
        var index = Index("<DataType><Name Namespace=\"MyLib\">ST_Data</Name><SubItem><Name>nLib</Name><Type>INT</Type></SubItem></DataType>" +
                          "<DataType><Name>ST_Data</Name><SubItem><Name>nOwn</Name><Type>INT</Type></SubItem></DataType>",
            "<Symbol><Name>G.lib</Name><BaseType Namespace=\"MyLib\">ST_Data</BaseType></Symbol>" +
            "<Symbol><Name>G.own</Name><BaseType>ST_Data</BaseType></Symbol>");

        CompiledSymbolCheck.Locate("G.lib.nLib", index).Should().NotBeNull();
        CompiledSymbolCheck.Locate("G.own.nOwn", index).Should().NotBeNull();
        CompiledSymbolCheck.Locate("G.own.nLib", index).Should().BeNull();
    }
}
