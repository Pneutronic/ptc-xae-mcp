using System.Collections;
using PtcXaeMcp.WinForms.TwinCat;

namespace PtcXaeMcp.Tests;

/// <summary>
/// #149: the EventLogger lists came back empty next to a correct count, because a late-bound coll.Item[i] does not
/// bind to the indexer of the managed interop collection. The reader enumerates, with the indexer as fallback.
/// </summary>
public sealed class ComCollectionTests
{
    [Fact]
    public void Enumerable_IsReadCompletely()
    {
        var items = ComCollection.Read(new[] { "a", "b", "c" }, _ => throw new InvalidOperationException(), 3);

        Assert.Equal(["a", "b", "c"], items.Cast<string>());
    }

    [Fact]
    public void FailingEnumerator_FallsBackToTheZeroBasedIndexer()
    {
        string[] data = ["a", "b"];

        var items = ComCollection.Read(new Failing(), i => data[i], 2);

        Assert.Equal(["a", "b"], items.Cast<string>());
    }

    [Fact]
    public void FailingEnumerator_FallsBackToTheOneBasedIndexer()
    {
        string[] data = ["a", "b"];

        var items = ComCollection.Read(new Failing(), i => i == 0 ? throw new ArgumentOutOfRangeException() : data[i - 1], 2);

        Assert.Equal(["a", "b"], items.Cast<string>());
    }

    [Fact]
    public void NothingReadable_ReturnsEmpty_SoTheCallerCanReportIt()
    {
        Assert.Empty(ComCollection.Read(new Failing(), _ => throw new InvalidOperationException(), 5));
        Assert.Empty(ComCollection.Read(new[] { "a" }, _ => "x", 0));
    }

    private sealed class Failing : IEnumerable
    {
        public IEnumerator GetEnumerator() => throw new InvalidOperationException("enumerator not supported");
    }
}
