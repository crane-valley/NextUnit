using System.Collections;
using System.Runtime.CompilerServices;

namespace NextUnit.SampleTests;

public sealed class ReferenceDataSourceTests
{
    public static async IAsyncEnumerable<TestDataReference<(int, int, int)>> IndexAsync(
        [EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        yield return new("small", "v1", ReadAsync, displayName: "Small sum", categories: ["Arithmetic"]);
        yield return new("large", "v2", ReadAsync, displayName: "Large sum", tags: ["Large"]);
    }

    private static async ValueTask<TestDataValue<(int, int, int)>?> ReadAsync(
        string key, string version, CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        return (key, version) switch
        {
            ("small", "v1") => new("small", "v1", (1, 2, 3)),
            ("large", "v2") => new("large", "v2", (100, 200, 300)),
            _ => null
        };
    }

    [Test]
    [TestData(nameof(IndexAsync))]
    public void Sum(int left, int right, int expected) => Assert.Equal(expected, left + right);

    public sealed class Rows : IEnumerable<TestDataReference<string?>>
    {
        public IEnumerator<TestDataReference<string?>> GetEnumerator()
        {
            yield return new("nullable", "v1", static (_, _, _) => new(new TestDataValue<string?>("nullable", "v1", null)));
        }

        // This arm would read the entire store. Only the typed index participates in discovery.
        IEnumerator IEnumerable.GetEnumerator() => throw new InvalidOperationException("Unexpected untyped read.");
    }

    public static Rows Index => new();

    public static Task<Rows> GetIndexAsync() => Task.FromResult(new Rows());

    [Test]
    [TestData(nameof(Index))]
    [TestData(nameof(GetIndexAsync))]
    public void MemberRowCanContainNull(string? value) => Assert.Null(value);

    [Test]
    [ClassDataSource<Rows>]
    public void ClassRowCanContainNull(string? value) => Assert.Null(value);
}
