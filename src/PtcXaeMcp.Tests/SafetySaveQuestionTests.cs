using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

public class SafetySaveQuestionTests
{
    private static XaeDialog Box(string className, params string[] texts) =>
        new((IntPtr)1, 1, IntPtr.Zero, className, "TcXaeShell",
            [.. texts.Select(t => new XaeControl((IntPtr)2, t is "Ja" or "Nein" ? "Button" : "Static", t))]);

    [Fact]
    public void ValidationQuestion_IsRecognised()
    {
        Assert.True(SafetySaveQuestion.IsValidationQuestion(
            Box("#32770", "Ja", "Nein", "There were validation errors, continue save?")));
    }

    [Theory]
    [InlineData("#32770", "This file has been modified outside the editor. Do you want to reload it?")]
    [InlineData("#32770", "Save changes to the following items?")]
    [InlineData("WindowsForms10.Window.8.app", "There were validation errors, continue save?")]
    public void OtherDialogs_AreLeftAlone(string className, string text)
    {
        Assert.False(SafetySaveQuestion.IsValidationQuestion(Box(className, "Ja", "Nein", text)));
    }
}
