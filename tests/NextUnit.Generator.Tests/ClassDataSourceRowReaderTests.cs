using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class ClassDataSourceRowReaderTests
{
    [Fact]
    public void ExpandSingle_SourceWithTwoArms_ReadsTheNamedArm()
    {
        var descriptor = CreateDescriptor(
            [typeof(DualRows)],
            [static source => DataSourceAdapter.FromEnumerable<TestDataRow<int>>((IEnumerable<TestDataRow<int>>)source)]);

        var testCase = Assert.Single(ClassDataSourceExpander.ExpandSingle(descriptor).ToList());
        Assert.Equal(new object?[] { TypedArmValue }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_SourceWithTwoArms_ReadUntyped_ReadsTheNonGenericArm()
    {
        var descriptor = CreateDescriptor([typeof(DualRows)], rowReaders: []);

        var testCase = Assert.Single(ClassDataSourceExpander.ExpandSingle(descriptor).ToList());
        Assert.Equal(new object?[] { UntypedArmValue }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_ReaderOnTheSecondSourceOnly_LeavesTheFirstOnItsDirectRead()
    {
        var descriptor = CreateDescriptor(
            [typeof(SingleArmRows), typeof(DualRows)],
            [null, static source => DataSourceAdapter.FromEnumerable<TestDataRow<int>>((IEnumerable<TestDataRow<int>>)source)]);

        var testCases = ClassDataSourceExpander.ExpandSingle(descriptor).ToList();

        Assert.Equal(2, testCases.Count);
        Assert.Equal(new object?[] { SingleArmValue }, testCases[0].Arguments);
        Assert.Equal(new object?[] { TypedArmValue }, testCases[1].Arguments);
    }

    [Fact]
    public void ExpandSingle_ReaderReturningNull_ContributesNoRows()
    {
        var descriptor = CreateDescriptor(
            [typeof(DualRows), typeof(SingleArmRows)],
            [static _ => null, null]);

        var testCase = Assert.Single(ClassDataSourceExpander.ExpandSingle(descriptor).ToList());
        Assert.Equal(new object?[] { SingleArmValue }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_ReaderThatCannotReadTheInstance_NamesTheSourceType()
    {
        var descriptor = CreateDescriptor(
            [typeof(SingleArmRows)],
            [static source => DataSourceAdapter.FromEnumerable<TestDataRow<int>>((IEnumerable<TestDataRow<int>>)source)]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => ClassDataSourceExpander.ExpandSingle(descriptor).ToList());

        Xunit.Assert.Contains(nameof(SingleArmRows), exception.Message, StringComparison.Ordinal);
    }

    private const int UntypedArmValue = 1;
    private const int TypedArmValue = 2;
    private const int SingleArmValue = 3;

    private static ClassDataSourceDescriptor CreateDescriptor(
        Type[] sourceTypes,
        DataSourceRowReaderDelegate?[] rowReaders) => new()
        {
            BaseId = "Tests.Echo",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Echo),
            DataSourceTypes = sourceTypes,
            ParameterTypes = [typeof(int)],
            SharedType = SharedType.None,
            DataSourceRowReaders = rowReaders
        };

    private sealed class Target
    {
        public void Echo(int value)
        {
        }
    }

    private sealed class DualRows : IEnumerable<object[]>, IEnumerable<TestDataRow<int>>
    {
        IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() => Untyped().GetEnumerator();

        IEnumerator<TestDataRow<int>> IEnumerable<TestDataRow<int>>.GetEnumerator() => Typed().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => Untyped().GetEnumerator();

        private static IEnumerable<object[]> Untyped()
        {
            yield return [UntypedArmValue];
        }

        private static IEnumerable<TestDataRow<int>> Typed()
        {
            yield return new TestDataRow<int>(TypedArmValue);
        }
    }

    private sealed class SingleArmRows : IEnumerable<object[]>
    {
        public IEnumerator<object[]> GetEnumerator() => Rows().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static IEnumerable<object[]> Rows()
        {
            yield return [SingleArmValue];
        }
    }
}
