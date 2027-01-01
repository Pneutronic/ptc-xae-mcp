using PtcXaeMcp.WinForms.Mcp;

namespace PtcXaeMcp.Tests;

/// <summary>The open questions of the multi round-trip confirmation: an answer counts once, for its call, in time.</summary>
public sealed class PendingQuestionsTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(180);

    private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private PendingQuestions Sut() => new(() => _now);

    [Fact]
    public void AnOpenQuestion_IsTakenOnce_AndTellsHowLongItTook()
    {
        var sut = Sut();
        string id = sut.Open("call", Lifetime);
        _now = _now.AddSeconds(7);

        Assert.True(sut.Take(id, "call", Lifetime, out TimeSpan took));
        Assert.Equal(TimeSpan.FromSeconds(7), took);
        Assert.False(sut.Take(id, "call", Lifetime, out _));
        Assert.Equal(0, sut.Count);
    }

    [Fact]
    public void AnIdThatWasNeverOpened_IsNotTaken()
    {
        Assert.False(Sut().Take("0123456789abcdef0123456789abcdef", "call", Lifetime, out _));
    }

    [Fact]
    public void AnAnswerForAnotherCall_IsNotTaken_AndUsesTheQuestionUp()
    {
        var sut = Sut();
        string id = sut.Open("tool\nhash-a\n10.1.1.1.1.1", Lifetime);

        Assert.False(sut.Take(id, "tool\nhash-b\n10.1.1.1.1.1", Lifetime, out _));
        Assert.False(sut.Take(id, "tool\nhash-a\n10.1.1.1.1.1", Lifetime, out _));
    }

    [Fact]
    public void AQuestionThatRanOut_IsNotTaken()
    {
        var sut = Sut();
        string id = sut.Open("call", Lifetime);
        _now = _now.Add(Lifetime).AddSeconds(1);

        Assert.False(sut.Take(id, "call", Lifetime, out _));
    }

    [Fact]
    public void QuestionsThatRanOut_AreDropped_WhenANewOneOpens()
    {
        var sut = Sut();
        sut.Open("old", Lifetime);
        _now = _now.Add(Lifetime).AddSeconds(1);
        sut.Open("new", Lifetime);

        Assert.Equal(1, sut.Count);
    }

    [Fact]
    public void TheListIsBounded_AndTheOldestQuestionGoesFirst()
    {
        var sut = Sut();
        string first = sut.Open("call", Lifetime);
        for (int i = 0; i < 100; i++)
        {
            _now = _now.AddMilliseconds(1);
            sut.Open("call", Lifetime);
        }

        Assert.Equal(100, sut.Count);
        Assert.False(sut.Take(first, "call", Lifetime, out _));
    }

    [Fact]
    public void EveryQuestionGetsItsOwnId()
    {
        var sut = Sut();
        Assert.NotEqual(sut.Open("call", Lifetime), sut.Open("call", Lifetime));
    }
}
