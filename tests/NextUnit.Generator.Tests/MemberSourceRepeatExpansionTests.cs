using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public class MemberSourceRepeatExpansionTests
{
    private const string BaseId = "Tests.Repeat";

    private static readonly int _limit = TestCaseExpansionLimits.ResolveFromEnvironment(registryBaseline: null);

    private static readonly string _rowIdPrefix =
        $"{BaseId}:{typeof(MemberSourceRepeatExpansionTests).FullName}.Rows";

    private static readonly string _classRowIdPrefix = $"{BaseId}:ClassData:{nameof(RowSource)}";

    [Fact]
    public async Task TestDataSourceWithRepeat_EmitsTheCountAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class DataTests
            {
                public static IEnumerable<object[]> Rows()
                {
                    yield return new object[] { 1, 2 };
                }

                [Test]
                [Repeat(5)]
                [TestData(nameof(Rows))]
                public void Run(int a, int b)
                {
                }
            }
            """);

        Assert.Equal(5, GeneratorDriverHarness.ReadSources(registry).TestData.Single().RepeatCount);
    }

    [Fact]
    public async Task ClassDataSourceWithRepeat_EmitsTheCountAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using System.Collections;
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator()
                {
                    yield return new object[] { 1, 2 };
                }

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [Repeat(4)]
                [ClassDataSource<Rows>]
                public void Run(int a, int b)
                {
                }
            }
            """);

        Assert.Equal(4, GeneratorDriverHarness.ReadSources(registry).ClassData.Single().RepeatCount);
    }

    [Fact]
    public async Task MemberSourcesWithoutRepeat_EmitNoCountAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using System.Collections;
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator()
                {
                    yield return new object[] { 1, 2 };
                }

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                public static IEnumerable<object[]> MemberRows()
                {
                    yield return new object[] { 1, 2 };
                }

                [Test]
                [TestData(nameof(MemberRows))]
                public void FromMember(int a, int b)
                {
                }

                [Test]
                [ClassDataSource<Rows>]
                public void FromClass(int a, int b)
                {
                }
            }
            """);

        var sources = GeneratorDriverHarness.ReadSources(registry);
        Assert.Null(sources.TestData.Single().RepeatCount);
        Assert.Null(sources.ClassData.Single().RepeatCount);
    }

    [Fact]
    public void TestData_WithRepeat_MultipliesTheRowsAndSuffixesTheIds()
    {
        var testCases = TestDataExpander
            .ExpandSingle(CreateTestDataDescriptor(repeatCount: 2), CancellationToken.None)
            .ToList();

        Assert.Equal(
            new[]
            {
                $"{_rowIdPrefix}[0]#0",
                $"{_rowIdPrefix}[0]#1",
                $"{_rowIdPrefix}[1]#0",
                $"{_rowIdPrefix}[1]#1",
            },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.Equal([0, 1, 0, 1], testCases.Select(testCase => testCase.RepeatIndex));
        Assert.All(testCases, testCase => Assert.EndsWith(
            $" (Repeat #{(testCase.RepeatIndex!.Value + 1).ToString(CultureInfo.InvariantCulture)})",
            testCase.DisplayName));

        Assert.Equal(new object?[] { 1, 2 }, testCases[1].Arguments);
    }

    [Fact]
    public void TestData_WithRepeatOfOne_StillSuffixesTheId()
    {
        var testCases = TestDataExpander
            .ExpandSingle(CreateTestDataDescriptor(repeatCount: 1), CancellationToken.None)
            .ToList();

        Assert.Equal(
            new[] { $"{_rowIdPrefix}[0]#0", $"{_rowIdPrefix}[1]#0" },
            testCases.Select(testCase => testCase.Id.Value));
    }

    [Fact]
    public void TestData_WithoutRepeat_KeepsTheBareIds()
    {
        var testCases = TestDataExpander
            .ExpandSingle(CreateTestDataDescriptor(repeatCount: null), CancellationToken.None)
            .ToList();

        Assert.Equal(
            new[] { $"{_rowIdPrefix}[0]", $"{_rowIdPrefix}[1]" },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.All(testCases, testCase => Assert.Null(testCase.RepeatIndex));
    }

    [Fact]
    public async Task TestData_AsyncSourceWithRepeat_MultipliesTheRowsAsync()
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = BaseId,
            DisplayName = "Run",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Run),
            DataSourceName = nameof(StreamRowsAsync),
            DataSourceType = typeof(MemberSourceRepeatExpansionTests),
            ParameterTypes = [typeof(int), typeof(int)],
            RepeatCount = 2,
            AsyncDataSourceProvider = static ct =>
                AsyncDataSourceAdapter.FromAsyncEnumerableAsync(StreamRowsAsync(ct), ct)
        };

        var testCases = await TestDataExpander.ExpandAsync(
            [descriptor],
            TestContext.Current.CancellationToken);

        Assert.Equal(4, testCases.Count);
        Assert.Equal(
            $"{BaseId}:{typeof(MemberSourceRepeatExpansionTests).FullName}.{nameof(StreamRowsAsync)}[1]#1",
            testCases[3].Id.Value);
    }

    [Fact]
    public void ClassDataSource_WithRepeat_MultipliesTheRowsAndSuffixesTheIds()
    {
        var testCases = ClassDataSourceExpander
            .ExpandSingle(CreateClassDataSourceDescriptor(repeatCount: 2))
            .ToList();

        Assert.Equal(
            new[]
            {
                $"{_classRowIdPrefix}[0]#0",
                $"{_classRowIdPrefix}[0]#1",
                $"{_classRowIdPrefix}[1]#0",
                $"{_classRowIdPrefix}[1]#1",
            },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.Equal([0, 1, 0, 1], testCases.Select(testCase => testCase.RepeatIndex));
        Assert.All(testCases, testCase => Assert.EndsWith(
            $" (Repeat #{(testCase.RepeatIndex!.Value + 1).ToString(CultureInfo.InvariantCulture)})",
            testCase.DisplayName));
    }

    [Fact]
    public void ClassDataSource_WithoutRepeat_KeepsTheBareIds()
    {
        var testCases = ClassDataSourceExpander
            .ExpandSingle(CreateClassDataSourceDescriptor(repeatCount: null))
            .ToList();

        Assert.Equal(
            new[] { $"{_classRowIdPrefix}[0]", $"{_classRowIdPrefix}[1]" },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.All(testCases, testCase => Assert.Null(testCase.RepeatIndex));
    }

    [Fact]
    public async Task DeferredTestData_WithRepeat_ReportsOneUnsuffixedPlaceholderAsync()
    {
        var invocations = 0;
        var descriptor = CreateTestDataDescriptor(repeatCount: 3, deferred: true, () => invocations++);

        var testCases = await TestDataExpander.ExpandAsync(
            [descriptor],
            TestContext.Current.CancellationToken);

        var placeholder = Assert.Single(testCases);
        Assert.Equal(0, invocations);
        Assert.Equal(_rowIdPrefix, placeholder.Id.Value);
        Assert.Null(placeholder.RepeatIndex);
        Assert.Same(descriptor, placeholder.DeferredDataSource);
    }

    [Fact]
    public async Task ExpandDeferredAsync_WithRepeat_MultipliesTheRowsAsync()
    {
        var testCases = await TestDataExpander.ExpandDeferredAsync(
            CreateTestDataDescriptor(repeatCount: 3, deferred: true),
            TestContext.Current.CancellationToken);

        Assert.Equal(6, testCases.Count);
        Assert.Equal($"{_rowIdPrefix}[0]#0", testCases[0].Id.Value);
        Assert.Equal($"{_rowIdPrefix}[1]#2", testCases[5].Id.Value);
        Assert.Equal([0, 1, 2, 0, 1, 2], testCases.Select(testCase => testCase.RepeatIndex));
    }

    [Fact]
    public async Task ExpandDeferredAsync_AsyncSourceWithRepeat_MultipliesTheRowsAsync()
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = BaseId,
            DisplayName = "Run",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Run),
            DataSourceName = nameof(StreamRowsAsync),
            DataSourceType = typeof(MemberSourceRepeatExpansionTests),
            ParameterTypes = [typeof(int), typeof(int)],
            DeferredEnumeration = true,
            RepeatCount = 2,
            AsyncDataSourceProvider = static ct =>
                AsyncDataSourceAdapter.FromAsyncEnumerableAsync(StreamRowsAsync(ct), ct)
        };

        var testCases = await TestDataExpander.ExpandDeferredAsync(
            descriptor,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, testCases.Count);
        Assert.Equal([0, 1, 0, 1], testCases.Select(testCase => testCase.RepeatIndex));
    }

    [Fact]
    public void TestData_RowsOverTheCap_AreNotRejected()
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = BaseId,
            DisplayName = "Run",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Run),
            DataSourceName = "ManyRows",
            DataSourceType = typeof(MemberSourceRepeatExpansionTests),
            ParameterTypes = [typeof(int), typeof(int)],
            DataSourceProvider = () => ManyRows(_limit + 1)
        };

        var testCases = TestDataExpander.ExpandSingle(descriptor, CancellationToken.None).ToList();

        Assert.Equal(_limit + 1, testCases.Count);
    }

    [Fact]
    public void TestData_RepeatOverTheCap_IsRejected()
    {
        var descriptor = CreateTestDataDescriptor(repeatCount: _limit + 1);

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, CancellationToken.None).ToList());

        Assert.Contains((_limit + 1).ToString(CultureInfo.InvariantCulture), exception.Message);
        Assert.Contains(_limit.ToString(CultureInfo.InvariantCulture), exception.Message);
    }

    [Fact]
    public async Task DeferredTestData_RepeatOverTheCap_IsRejectedWithoutReadingTheSourceAsync()
    {
        var invocations = 0;
        var descriptor = CreateTestDataDescriptor(repeatCount: _limit + 1, deferred: true, () => invocations++);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await TestDataExpander.ExpandAsync(
                [descriptor],
                TestContext.Current.CancellationToken));

        Assert.Equal(0, invocations);
    }

    [Fact]
    public void TestData_NonPositiveRepeat_IsRejected()
    {
        var descriptor = CreateTestDataDescriptor(repeatCount: 0);

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, CancellationToken.None).ToList());

        Assert.Contains("not positive", exception.Message);
    }

    [Fact]
    public void ClassDataSource_NonPositiveRepeat_IsRejected()
    {
        var descriptor = CreateClassDataSourceDescriptor(repeatCount: -1);

        var exception = Assert.Throws<InvalidOperationException>(
            () => ClassDataSourceExpander.ExpandSingle(descriptor).ToList());

        Assert.Contains("not positive", exception.Message);
    }

    [Fact]
    public void ClassDataSource_RepeatOverTheCap_IsRejected()
    {
        var descriptor = CreateClassDataSourceDescriptor(repeatCount: _limit + 1);

        var exception = Assert.Throws<InvalidOperationException>(
            () => ClassDataSourceExpander.ExpandSingle(descriptor).ToList());

        Assert.Contains(_limit.ToString(CultureInfo.InvariantCulture), exception.Message);
    }

    [Fact]
    public void TestData_RepeatUnderTheRegistryCap_IsAdmitted()
    {
        var descriptor = CreateTestDataDescriptor(repeatCount: _limit + 1);

        var testCases = TestDataExpander
            .ExpandSingle(descriptor, CancellationToken.None, registryMaxTestCasesPerMethod: _limit + 1)
            .ToList();

        Assert.Equal(2 * (_limit + 1), testCases.Count);
    }

    private static TestDataDescriptor CreateTestDataDescriptor(
        int? repeatCount,
        bool deferred = false,
        Action? onInvoke = null) =>
        new()
        {
            BaseId = BaseId,
            DisplayName = "Run",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Run),
            DataSourceName = "Rows",
            DataSourceType = typeof(MemberSourceRepeatExpansionTests),
            ParameterTypes = [typeof(int), typeof(int)],
            DeferredEnumeration = deferred,
            RepeatCount = repeatCount,
            DataSourceProvider = () =>
            {
                onInvoke?.Invoke();
                return Rows();
            }
        };

    private static ClassDataSourceDescriptor CreateClassDataSourceDescriptor(int? repeatCount) =>
        new()
        {
            BaseId = BaseId,
            DisplayName = "Run",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Run),
            ParameterTypes = [typeof(int), typeof(int)],
            DataSourceTypes = [typeof(RowSource)],
            DataSourceFactories = [static () => new RowSource()],
            RepeatCount = repeatCount
        };

    private static IEnumerable<object[]> Rows()
    {
        yield return [1, 2];
        yield return [3, 4];
    }

    private static IEnumerable<object[]> ManyRows(int count)
    {
        for (var index = 0; index < count; index++)
        {
            yield return [index, index];
        }
    }

    private static async IAsyncEnumerable<object[]> StreamRowsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return [1, 2];
        yield return [3, 4];
    }

    private static async Task<string> GenerateRegistryAsync(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken);

        return driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();
    }

    private sealed class RowSource : IEnumerable<object[]>
    {
        public IEnumerator<object[]> GetEnumerator() => Rows().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Target
    {
        public void Run(int a, int b) => _ = a + b;
    }
}
