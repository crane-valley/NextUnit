using System.Collections;

namespace NextUnit.Core.Tests;

public sealed class ResourceLifetimeTests
{
    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(false, false)]
    public void EmptyAssertionsReleaseTheirIterator(bool expectEmpty, bool hasRow)
    {
        var rows = new Rows(hasRow);
        void Check()
        {
            if (expectEmpty)
            {
                Assert.Empty(rows);
            }
            else
            {
                Assert.NotEmpty(rows);
            }
        }

        if (expectEmpty == hasRow)
        {
            Assert.Throws<AssertionFailedException>(Check);
        }
        else
        {
            Check();
        }
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    public void EmptyAssertionsPreserveBothFailures()
    {
        var rows = new Rows(true) { FailRead = true, FailDispose = true };
        var error = Assert.Throws<AggregateException>(() => Assert.NotEmpty(rows));
        Assert.Equal("read", error.InnerExceptions[0].Message);
        Assert.Equal("dispose", error.InnerExceptions[1].Message);
        Assert.Equal(1, rows.Disposals);

        var failed = new Rows(true) { FailDispose = true };
        var assertion = Assert.Throws<AggregateException>(() => Assert.Empty(failed, "expected empty"));
        Assert.Equal("expected empty", assertion.InnerExceptions[0].Message);
        Assert.Equal(1, failed.Disposals);
    }

    private sealed class Rows(bool hasRow) : IEnumerable, IEnumerator, IDisposable
    {
        public bool FailRead { get; init; }
        public bool FailDispose { get; init; }
        public int Disposals { get; private set; }
        public object Current => throw new InvalidOperationException("An empty check must not read the item.");
        public IEnumerator GetEnumerator() => this;
        public bool MoveNext() => FailRead ? throw new InvalidOperationException("read") : hasRow;
        public void Reset() => throw new NotSupportedException();

        public void Dispose()
        {
            Disposals++;
            if (FailDispose)
            {
                throw new InvalidOperationException("dispose");
            }
        }
    }
}

public sealed class StaticClassHookTests
{
    private static bool _ready;

    public StaticClassHookTests()
    {
        Assert.True(_ready, "The class hook must precede test instance construction.");
    }

    [Before(LifecycleScope.Class)]
    public static void SetUp() => _ready = true;

    [After(LifecycleScope.Class)]
    public static void TearDown() => _ready = false;

    [Test]
    public void InstanceTest() => Assert.True(_ready);

    [Test]
    public static void StaticTest() => Assert.True(_ready);
}

public sealed class InstanceClassHookTests : IDisposable
{
    private static int _live;

    public InstanceClassHookTests() => Interlocked.Increment(ref _live);

    [Before(LifecycleScope.Class)]
    public void SetUp() => Assert.Equal(1, _live);

    [After(LifecycleScope.Class)]
    public void TearDown() => Assert.Equal(1, _live);

    [Test]
    [Repeat(2)]
    public static void StaticTest() => Assert.Equal(1, _live);

    public void Dispose() => Interlocked.Decrement(ref _live);
}
