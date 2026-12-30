using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class TestDataRowTests
{
    [Fact]
    public void TestDataExpander_TypedTupleRow_PreservesArgumentsAndMetadata()
    {
        var descriptor = CreateTestDataDescriptor();

        var testCase = Assert.Single(
            TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken));

        Assert.Equal("adds positive values", testCase.DisplayName);
        Assert.Equal(new object?[] { 2, 3, 5 }, testCase.Arguments);
        Assert.Equal(new[] { "Method", "Row" }, testCase.Categories);
        Assert.Equal(new[] { "Fast", "Smoke" }, testCase.Tags);
        Assert.True(testCase.IsSkipped);
        Assert.Equal("Tracked issue", testCase.SkipReason);
        Assert.Equal(
            $"{descriptor.BaseId}:{typeof(TestDataRowTests).FullName}.{nameof(GetRows)}[0]",
            testCase.Id.Value);
    }

    [Fact]
    public async Task TestDataExpander_ManualDescriptor_CreatesReflectionFallbackAsync()
    {
        var testCase = Assert.Single(
            TestDataExpander.ExpandSingle(CreateTestDataDescriptor(), TestContext.Current.CancellationToken));

        Xunit.Assert.NotNull(testCase.TestMethodWithArguments);
        var invoker = testCase.TestMethodWithArguments!;
        await invoker(
            new Target(),
            testCase.Arguments!,
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ReflectionInvoker_ValueTask_PropagatesPostAwaitExceptionAsync()
    {
        var invoker = ReflectionTestInvokerFactory.Create(
            typeof(ValueTaskTarget),
            nameof(ValueTaskTarget.ThrowAsync),
            Type.EmptyTypes);

        Xunit.Assert.NotNull(invoker);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoker!(new ValueTaskTarget(), [], TestContext.Current.CancellationToken));

        Assert.Equal("ValueTask failed", exception.Message);
    }

    [Fact]
    public async Task ReflectionInvoker_GenericValueTask_PropagatesPostAwaitExceptionAsync()
    {
        var invoker = ReflectionTestInvokerFactory.Create(
            typeof(ValueTaskTarget),
            nameof(ValueTaskTarget.ThrowGenericAsync),
            Type.EmptyTypes);

        Xunit.Assert.NotNull(invoker);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoker!(new ValueTaskTarget(), [], TestContext.Current.CancellationToken));

        Assert.Equal("ValueTask<int> failed", exception.Message);
    }

    [Fact]
    public void ClassDataSourceExpander_TypedTupleRow_PreservesArgumentsAndMetadata()
    {
        var descriptor = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceTypes = [typeof(RowSource)],
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            Categories = ["Method"],
            Tags = ["Fast"]
        };

        var testCase = Assert.Single(ClassDataSourceExpander.ExpandSingle(descriptor));

        Assert.Equal("class row", testCase.DisplayName);
        Assert.Equal(new object?[] { 4, 5, 9 }, testCase.Arguments);
        Assert.Equal(new[] { "Method", "ClassSource" }, testCase.Categories);
        Assert.Equal(new[] { "Fast", "Database" }, testCase.Tags);
        Assert.False(testCase.IsSkipped);
        Assert.Null(testCase.SkipReason);
        Assert.Equal("Tests.Add:ClassData:RowSource[0]", testCase.Id.Value);
    }

    [Fact]
    public void KeyedRows_PreserveTheSameIdAcrossRotationsAndRepeat()
    {
        TestDataDescriptor Source(params int[] order) => new()
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "Rows",
            DataSourceProvider = () => order.Select(id =>
                new TestDataRow<(int, int, int)>((id, 1, id + 1), displayName: "identical") { Key = $"parcel-{id}" }),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            RepeatCount = 2
        };

        var token = TestContext.Current.CancellationToken;
        var first = TestDataExpander.ExpandSingle(Source(1, 2, 3), token).ToArray();
        var rotated = TestDataExpander.ExpandSingle(Source(2, 3, 1), token).ToDictionary(test => test.Id);
        Assert.Equal(6, first.Length);
        Assert.Equal(6, rotated.Count);
        Assert.EndsWith("[key-parcel-2]#1", first[3].Id.Value);
        foreach (var test in first)
        {
            Assert.Equal(test.Arguments, rotated[test.Id].Arguments);
        }

        var error = Assert.Throws<InvalidOperationException>(() =>
            TestDataExpander.ExpandSingle(Source(2, 1, 2), token).ToArray());
        Assert.Contains("Duplicate test data key", error.Message);
    }

    [Fact]
    public async Task Replay_KeepsOnlyExactRowsWithoutHidingUnselectedKeyCollisionsAsync()
    {
        var rows = new List<TestDataRow<(int, int, int)>>
        {
            new((1, 1, 2), categories: ["Other"], tags: ["Large"]) { Key = "A" },
            new((2, 2, 4)),
            new((3, 3, 6), categories: ["Fast"], tags: ["Small"]) { Key = "a" }
        };
        var source = new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "Rows",
            DataSourceProvider = () => rows,
            ParameterTypes = [typeof(int), typeof(int), typeof(int)]
        };
        var uid = TestDataExpander.BuildRowIdPrefix(source) + "[key-a]";
        var selection = new ReplayRowSelection([uid], skipUserFormatting: false);
        var cases = new List<TestCaseDescriptor>();
        var token = TestContext.Current.CancellationToken;
        await TestDataExpander.AppendAsync(cases, [source], token, null, selection);
        var selected = Assert.Single(cases);
        Assert.Equal(uid, selected.Id.Value);
        Assert.Equal(new object?[] { 3, 3, 6 }, selected.Arguments);
        Assert.Equal("Fast", Assert.Single(selected.Categories));
        Assert.Equal("Small", Assert.Single(selected.Tags));
        Assert.Null(selected.RepeatIndex);

        rows.Add(rows[0]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDataExpander.AppendAsync([], [source], token, null, selection).AsTask());
        Assert.Contains("Duplicate test data key 'A'", error.Message);
    }

    [Fact]
    public async Task Replay_CustomFormattersCanObserveEarlierPrimitiveRowsAsync()
    {
        var source = new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DisplayNameFormatterType = typeof(CountingFormatter),
            DataSourceName = "Rows",
            DataSourceProvider = () => new TestDataRow<(int, int, int)>[]
            {
                new((0, 0, 0), displayName: "Named row") { Key = "named" },
                new((1, 1, 2)) { Key = "first" },
                new((2, 2, 4)) { Key = "last" }
            },
            ParameterTypes = [typeof(int), typeof(int), typeof(int)]
        };
        var uid = TestDataExpander.BuildRowIdPrefix(source) + "[key-last]";
        foreach (var skip in new[] { false, true })
        {
            var formatter = (CountingFormatter)DisplayNameBuilder.GetFormatter(typeof(CountingFormatter));
            var before = formatter.Calls;
            var cases = new List<TestCaseDescriptor>();
            await TestDataExpander.AppendAsync(cases, [source], TestContext.Current.CancellationToken, null,
                new ReplayRowSelection([uid], skip));
            var selected = Assert.Single(cases, test => test.Id.Value == uid);
            Assert.DoesNotContain(cases, test => test.Id.Value.EndsWith("[key-named]", StringComparison.Ordinal));
            Assert.Equal(before + (skip ? 1 : 2), formatter.Calls);
            Assert.Equal($"Call {formatter.Calls}, row 2", selected.DisplayName);
        }
    }

    public sealed class CountingFormatter : IDisplayNameFormatter
    {
        public int Calls { get; private set; }
        public string Format(DisplayNameContext context) => $"Call {++Calls}, row {context.ArgumentSetIndex}";
    }

    [Fact]
    public void ClassRows_KeysAreOrdinalAndIndependentOfPositions()
    {
        var source = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceTypes = [typeof(KeyedSource)],
            ParameterTypes = [typeof(int), typeof(int), typeof(int)]
        };
        var ids = ClassDataSourceExpander.ExpandSingle(source).Select(test => test.Id.Value).ToArray();

        Assert.Equal(new[]
        {
            "Tests.Add:ClassData:KeyedSource[key-A]",
            "Tests.Add:ClassData:KeyedSource[1]",
            "Tests.Add:ClassData:KeyedSource[key-a]"
        }, ids);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("01", false)]
    [InlineData("abc", false)]
    [InlineData("+1", false)]
    [InlineData("-1", false)]
    [InlineData("1 ", false)]
    [InlineData("2147483648", false)]
    [InlineData("0", true)]
    [InlineData("10", true)]
    public void Replay_OnlyScansRepeatsForCanonicalIndices(string suffix, bool expected)
    {
        const string row = "Tests.Add:Cases[key-a]";
        var selection = new ReplayRowSelection([row + "#" + suffix], skipUserFormatting: false);
        Assert.Equal(expected, selection.IncludesRepeatOf(row));
    }

    [Fact]
    public void ClassReplay_OnlyProjectsRequestedIterationsInDiscoveryOrder()
    {
        var source = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceTypes = [typeof(KeyedSource)],
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            RepeatCount = 3
        };
        var prefix = ClassDataSourceExpander.BuildRowIdPrefix(source);
        var replay = new ReplayRowSelection(
            [prefix + "[key-a]#2", prefix + "[key-a]#0", prefix + "[key-A]#01", prefix + "[1]#3"], false);
        var store = new SharedInstanceStore();
        try
        {
            var cases = ClassDataSourceExpander.Expand([source], null, store, replay).ToArray();
            Assert.Equal(new[] { prefix + "[key-a]#0", prefix + "[key-a]#2" }, cases.Select(c => c.Id.Value).ToArray());
            Assert.Equal(new int?[] { 0, 2 }, cases.Select(c => c.RepeatIndex).ToArray());
            Assert.Equal(new object?[] { 3, 3, 6 }, cases[0].Arguments);
        }
        finally
        {
            store.DisposeAll();
        }
    }

    [Fact]
    public void ClassRows_DuplicateKeysAcrossSourcesAreRejected()
    {
        var source = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceTypes = [typeof(KeyedSource), typeof(KeyedSource)],
            ParameterTypes = [typeof(int), typeof(int), typeof(int)]
        };
        var error = Assert.Throws<InvalidOperationException>(() =>
            ClassDataSourceExpander.ExpandSingle(source).ToArray());
        Assert.Contains("Duplicate test data key", error.Message);

        var replay = new ReplayRowSelection([ClassDataSourceExpander.BuildRowIdPrefix(source) + "[key-a]"], false);
        var store = new SharedInstanceStore();
        try
        {
            var collision = Assert.Throws<InvalidOperationException>(() =>
                ClassDataSourceExpander.Expand([source], null, store, replay).ToArray());
            Assert.Equal(error.Message, collision.Message);
        }
        finally
        {
            store.DisposeAll();
        }
    }

    [Fact]
    public void TestDataRow_KeyRejectsInvalidLabelsBeforeTheyReachAnId()
    {
        foreach (var key in new[] { "", " ", "x]", "x#1", "a/b", "a\nb", "é", "１", "\0", " a", "a ", new string('a', 65) })
        {
            Assert.Throws<ArgumentException>(() => new TestDataRow<int>(1) { Key = key });
        }

        Assert.Null(new TestDataRow<int>(1).Key);
        Assert.Equal(64, new TestDataRow<int>(1) { Key = new string('_', 64) }.Key!.Length);
    }

    private sealed class KeyedSource : IEnumerable<TestDataRow<(int, int, int)>>
    {
        public IEnumerator<TestDataRow<(int, int, int)>> GetEnumerator()
        {
            yield return new((1, 1, 2)) { Key = "A" };
            yield return new((2, 2, 4));
            yield return new((3, 3, 6)) { Key = "a" };
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void TestDataRow_InvalidMetadata_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => new TestDataRow<int>(1, categories: ["Valid", " "]));
        Assert.Throws<ArgumentException>(
            () => new TestDataRow<int>(1, tags: ["Valid", ""]));
        Assert.Throws<ArgumentException>(
            () => new TestDataRow<int>(1, skipReason: " "));
    }

    [Fact]
    public void TestDataRow_ScalarEnumerableAndNull_RemainSingleArguments()
    {
        var values = new List<int> { 1, 2 };

        var enumerableRow = TestDataRowResolver.Resolve(new TestDataRow<List<int>>(values));
        var nullRow = TestDataRowResolver.Resolve(new TestDataRow<string?>(null));

        Assert.Equal(new object?[] { values }, enumerableRow.Arguments);
        Assert.Equal(new object?[] { null }, nullRow.Arguments);
    }

    public static IEnumerable<TestDataRow<(int A, int B, int Expected)>> GetRows()
    {
        yield return new TestDataRow<(int A, int B, int Expected)>(
            (2, 3, 5),
            displayName: "adds positive values",
            categories: ["Row", "Method"],
            tags: ["Smoke", "Fast"],
            skipReason: "Tracked issue");
    }

    private static TestDataDescriptor CreateTestDataDescriptor() => new()
    {
        BaseId = "Tests.Add",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Add),
        DataSourceName = nameof(GetRows),
        DataSourceType = typeof(TestDataRowTests),
        ParameterTypes = [typeof(int), typeof(int), typeof(int)],
        Categories = ["Method"],
        Tags = ["Fast"]
    };

    private sealed class Target
    {
        public void Add(int a, int b, int expected)
        {
        }
    }

    private sealed class RowSource : IEnumerable<TestDataRow<(int A, int B, int Expected)>>
    {
        public IEnumerator<TestDataRow<(int A, int B, int Expected)>> GetEnumerator()
        {
            yield return new TestDataRow<(int A, int B, int Expected)>(
                (4, 5, 9),
                displayName: "class row",
                categories: ["ClassSource"],
                tags: ["Database"]);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ValueTaskTarget
    {
        public async ValueTask ThrowAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("ValueTask failed");
        }

        public async ValueTask<int> ThrowGenericAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("ValueTask<int> failed");
        }
    }
}
