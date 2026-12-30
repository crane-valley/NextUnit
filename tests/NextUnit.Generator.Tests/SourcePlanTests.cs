using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public sealed class SourcePlanTests
{
    private const string Settings =
        "[Repeat(2), NotInParallel(\"db\", \"disk\"), ParallelGroup(\"group\"), ParallelLimit(3), Skip(\"later\"), " +
        "Explicit(\"manual\"), Category(\"Slow\"), Tag(\"Nightly\"), Timeout(1234), Retry<Policy>(2, 25), " +
        "Flaky(\"network\"), Culture(\"de-DE\"), UICulture(\"ja-JP\"), DisplayName(\"named {0}\"), " +
        "DisplayNameFormatter<Formatter>, ExecutionPriority(7), DependsOn(nameof(Plain), ProceedOnFailure = true)]";

    private const string Source = $$"""
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;
        using NextUnit;
        using NextUnit.Core;
        using NextUnit.Internal;

        namespace TestProject;

        public class Rows : List<object[]> { public Rows() => Add([1, "own"]); }
        public class MoreRows : List<object[]> { public MoreRows() => Add([2, "more"]); }

        public class Left : List<object[]>;
        public class Right : List<object[]>
        {
            public static implicit operator Right(Left left) => throw new InvalidOperationException("converted");
        }

        public class Convertible
        {
            [Test, ClassDataSource<Left, Right>] public static void Both(int number) { }
        }
        public class Numbers : List<int> { public Numbers() => Add(11); }

        public class DualRows : IEnumerable<object[]>, IEnumerable<TestDataRow<int>>
        {
            IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() => throw new NotSupportedException();
            IEnumerator<TestDataRow<int>> IEnumerable<TestDataRow<int>>.GetEnumerator() { yield return new(5); }
            IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
        }

        public static class Elsewhere
        {
            public static IEnumerable<object[]> Far => [[3, "far"]];
            private static IEnumerable<object[]> Hidden => [];
        }

        public class Policy : IRetryPolicy
        {
            public ValueTask<bool> ShouldRetryAsync(RetryContext context) => new(true);
        }

        public class Formatter : IDisplayNameFormatter
        {
            public string Format(DisplayNameContext context) => context.MethodName;
        }

        public class Cart(ITestOutput output, ITestContext context)
        {
            private static readonly List<string> _calls = [];

            public static IEnumerable<object[]> Near => [[0, "near"]];
            private static IEnumerable<object[]> Unbound => [];
            public static IEnumerable<string> Names() => ["a", "b"];
            public static async IAsyncEnumerable<object[]> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
            {
                await Task.Yield();
                yield return [4, "stream"];
            }

            [Before(LifecycleScope.Test)] public void Setup() => _calls.Add("setup");

            [Test] public void Plain() { }

            [Test, TestData(nameof(Near)), TestData(nameof(Elsewhere.Far), MemberType = typeof(Elsewhere), DeferredEnumeration = true)]
            public void Members(int number, string text) => _calls.Add("Members");
            [Test, TestData(nameof(StreamAsync)), TestData(nameof(Unbound)), TestData("Hidden", MemberType = typeof(Elsewhere))]
            public Task Streams(int number, string text, CancellationToken token) { _calls.Add("Streams"); return Task.CompletedTask; }
            [Test, TestData(nameof(Near))] {{Settings}}
            public void MemberSettings(int number, string text) => _calls.Add("MemberSettings");

            [Test, ClassDataSource<Rows, MoreRows>(Shared = SharedType.Keyed, Key = "tab\tkey")]
            public ValueTask Classes(int number, string text) { _calls.Add("Classes"); return default; }
            [Test, ClassDataSource<Rows, DualRows>]
            public static void Readers(object value) => _calls.Add("Readers");
            [Test, ClassDataSource<Rows>] {{Settings}}
            public void ClassSettings(int number, string text) => _calls.Add("ClassSettings");

            [Test]
            public void Parameters(
                [Values(1, 2)] int inline, [ValuesFromMember(nameof(Names))] string member,
                [ValuesFrom<Numbers>(Shared = SharedType.PerClass)] int shared, CancellationToken token) => _calls.Add("Parameters");
            [Test] {{Settings}}
            public void ParameterSettings([Values(3)] int inline) => _calls.Add("ParameterSettings");

            public static string[] ReadRows(CancellationToken token)
            {
                var registry = GeneratedTestRegistryStore.Current!;
                return [.. registry.TestDataDescriptors.Select(Show), .. registry.ClassDataSourceDescriptors.Select(Show),
                    .. registry.CombinedDataSourceDescriptors.Select(Show)];
            }

            private static string Show(object? value) => value switch
            {
                null => "null",
                TestMethodWithArgumentsDelegate test => Invoke(test),
                LifecycleMethodDelegate hook => Try(() => { hook(new Cart(null!, null!), default).Wait(); return Last(); }),
                TestClassFactoryDelegate create => Show(create(null!, null!)?.GetType()),
                RetryPolicyFactoryDelegate create => Show(create().GetType()),
                DataSourceProviderDelegate read => Try(() => read() is IEnumerable<TestDataRow<int>> rows ? Show(rows.GetType()) : Show(read())),
                AsyncDataSourceProviderDelegate read => Show(read(default).ToBlockingEnumerable()),
                DataSourceRowReaderDelegate read => Show(read(new DualRows())),
                string or Type or Enum or bool or int => value.ToString()!,
                IEnumerable items => $"[{string.Join(", ", items.Cast<object?>().Select(Show))}]",
                _ => $"{value.GetType().Name}({string.Join("; ", value.GetType().GetProperties().Select(p => $"{p.Name}={Show(p.GetValue(value))}"))})",
            };

            private static string Invoke(TestMethodWithArgumentsDelegate test)
            {
                object?[][] rows = [[1, "x"], [1, "x", 2], [1]];
                foreach (var row in rows)
                {
                    _calls.Clear();
                    try { test(new Cart(null!, null!), row, default).Wait(); }
                    catch (IndexOutOfRangeException) { }
                    if (_calls.Count != 0) { return Last(); }
                }

                return "not called";
            }

            private static string Last() => _calls[^1];
            private static string Try(Func<string> read) { try { return read(); } catch (InvalidOperationException error) { return error.Message; } }
        }
        """;

    [Fact]
    public async Task Descriptors_MatchTheRegistryForAnOlderCoreAsync()
    {
        var token = TestContext.Current.CancellationToken;
        var planned = await ReadDescriptorsAsync(olderCore: false, token);
        var older = await ReadDescriptorsAsync(olderCore: true, token);

        Xunit.Assert.Equal(older, planned);
        Assert.Equal(12, planned.Length);
    }

    private static async Task<string[]> ReadDescriptorsAsync(bool olderCore, CancellationToken token)
    {
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            Source, OutputKind.DynamicallyLinkedLibrary, token, olderCore ? [GeneratorDriverHarness.HidePlanReader] : null);
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Xunit.Assert.Equal([], diagnostics.Select(static diagnostic => diagnostic.ToString()));
        var registry = generated.SyntaxTrees.Single(static tree => tree.FilePath.EndsWith("GeneratedTestRegistry.g.cs", StringComparison.Ordinal));
        Assert.Equal(olderCore, !registry.ToString().Contains("ReadSources(", StringComparison.Ordinal));
        return GeneratorDriverHarness.ReadRows(generated, "TestProject.Cart", token);
    }
}
