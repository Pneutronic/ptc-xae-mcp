using PtcXaeMcp.WinForms.TwinCat;
using Xunit;

namespace PtcXaeMcp.Tests;

public sealed class SafetyProjectLocatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "safloc_" + Guid.NewGuid().ToString("N"));

    public SafetyProjectLocatorTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Tsproj(string safetyXml)
    {
        string p = Path.Combine(_dir, "Sol.tsproj");
        File.WriteAllText(p, $"<?xml version=\"1.0\"?><TcSmProject><Project><System/>{safetyXml}</Project></TcSmProject>");
        return p;
    }

    private string Touch(string rel, string text = "")
    {
        string p = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
        return p;
    }

    [Fact]
    public void FindsTheConventionalFolderNextToTheXti()
    {
        string ts = Tsproj("<Safety><Project File=\"SafetyTest.xti\"/></Safety>");
        Touch("SafetyTest.xti");
        string splc = Touch(Path.Combine("SafetyTest", "SafetyTest.splcproj"));
        Assert.Equal(splc, SafetyProjectLocator.Find(ts));
    }

    [Fact]
    public void PrefersTheProjectTheXtiNames()
    {
        string ts = Tsproj("<Safety><Project File=\"A.xti\"/></Safety>");
        Touch("A.xti", "<X Path=\"Other\\Real.splcproj\"/>");
        string real = Touch(Path.Combine("Other", "Real.splcproj"));
        Touch(Path.Combine("A", "A.splcproj"));
        Assert.Equal(real, SafetyProjectLocator.Find(ts));
    }

    [Fact]
    public void FallsBackToAnySplcprojBelowTheSolution_ButNotInBoot()
    {
        string ts = Tsproj("<Safety><Project File=\"Missing.xti\"/></Safety>");
        Touch(Path.Combine("_Boot", "x.splcproj"));
        string splc = Touch(Path.Combine("Saf", "Saf.splcproj"));
        Assert.Equal(splc, SafetyProjectLocator.Find(ts));
    }

    // A TwinSAFE project added in the 4026 XAE is written inline: <Project PrjFilePath=…> with no File attribute.
    [Fact]
    public void FindsAnInlineProjectByPrjFilePath()
    {
        string ts = Tsproj("<Safety><Project GUID=\"{747CF1D3-14B6-44F9-B924-64DE172BBB69}\" Name=\"Untitled1\" " +
                           "PrjFilePath=\"Untitled1\\Untitled1.splcproj\" TmcFilePath=\"Untitled1\\Untitled1.tmc\">" +
                           "<Instance Id=\"#x01010010\"><Name>Untitled1 Instance</Name></Instance></Project></Safety>");
        Touch(Path.Combine("Aaa", "A.splcproj"));   // shorter path: the folder fallback would pick this one
        string splc = Touch(Path.Combine("Untitled1", "Untitled1.splcproj"));
        Assert.Equal(splc, SafetyProjectLocator.Find(ts));
    }

    [Fact]
    public void InlineProjectWithMissingFile_FallsBackToTheFolderSearch()
    {
        string ts = Tsproj("<Safety><Project Name=\"Gone\" PrjFilePath=\"Gone\\Gone.splcproj\"/></Safety>");
        string splc = Touch(Path.Combine("Saf", "Saf.splcproj"));
        Assert.Equal(splc, SafetyProjectLocator.Find(ts));
    }

    [Fact]
    public void NoSafetyEntry_IsNull() => Assert.Null(SafetyProjectLocator.Find(Tsproj("")));

    [Fact]
    public void NoSafetyEntry_IgnoresAStraySplcproj()
    {
        string ts = Tsproj("");
        Touch(Path.Combine("Saf", "Saf.splcproj"));
        Assert.Null(SafetyProjectLocator.Find(ts));
    }

    [Fact]
    public void UnreadableTsproj_IsNull() => Assert.Null(SafetyProjectLocator.Find(Path.Combine(_dir, "none.tsproj")));
}
