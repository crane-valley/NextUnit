using NextUnit.Analyzers.Analyzers;
using NextUnit.Analyzers.Tests.Verifiers;
using Xunit;

namespace NextUnit.Analyzers.Tests;

public sealed class CollectionNotEqualAnalyzerTests
{
    [Fact]
    public async Task ReportsArrayAndListDefaultEqualityAsync()
    {
        const string source = """
            using System.Collections.Generic;
            using Check = NextUnit.Assert;
            using static NextUnit.Assert;

            public class Tests
            {
                public void Compare(int[] left, int[] right, List<string> names)
                {
                    {|#0:Check.NotEqual(left, right)|};
                    {|#1:NotEqual(actual: names, notExpected: new List<string>(), message: "names")|};
                    {|#2:Check.NotEqual<int[]>(left, right, null)|};
                }
            }
            """;
        const string advice = "uses default equality here. Use Assert.NotSequenceEqual for ordered elements or Assert.NotSame for distinct references.";
        await CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.VerifyAnalyzerAsync(
            source,
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(0).WithArguments("NotEqual", advice),
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(1).WithArguments("NotEqual", advice),
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(2).WithArguments("NotEqual", advice));
    }

    [Fact]
    public async Task WarnsAgainstShallowComparisonsForNestedCollectionsAsync()
    {
        const string source = """
            using System.Collections.Generic;
            using NextUnit;
            public class Tests
            {
                public void Compare(int[][] left, int[][] right, List<List<int>> rows)
                {
                    {|#0:Assert.NotEqual(left, right)|};
                    {|#1:Assert.NotSequenceEqual(left, right)|};
                    {|#2:Assert.NotEqual(rows, new List<List<int>>())|};
                    {|#3:Assert.NotSequenceEqual(rows, new List<List<int>>())|};
                    Assert.NotSequenceEqual(left[0], right[0]);
                }
            }
            """;
        const string advice = "does not compare nested contents. Compare each inner sequence explicitly.";
        await CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.VerifyAnalyzerAsync(
            source,
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(0).WithArguments("NotEqual", advice),
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(1).WithArguments("NotSequenceEqual", advice),
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(2).WithArguments("NotEqual", advice),
            CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.Diagnostic("NU0025").WithLocation(3).WithArguments("NotSequenceEqual", advice));
    }

    [Fact]
    public async Task IgnoresExplicitComparisonsOtherApisAndUnknownCollectionSemanticsAsync()
    {
        const string source = """
            using System.Collections.Generic;
            using NextUnit;

            public class Derived : List<int> { }
            public class Tests
            {
                public static void NotEqual<T>(T a, T b, string message = null) { }

                public void Compare<T>(int[] values, T item, Derived custom, IEnumerable<int> source)
                {
                    Assert.NotEqual(values, null);
                    Assert.NotEqual(default(int[]), values);
                    Assert.NotEqual(1, 2);
                    Assert.NotEqual("a", "b");
                    Assert.NotEqual(item, item);
                    Assert.NotEqual(source, source);
                    Assert.NotEqual(custom, new Derived());
                    Assert.NotEqual(new int[1, 1], new int[1, 1]);
                    Assert.NotEqual<object>(values, values);
                    Assert.NotSame(values, values);
                    Assert.NotSequenceEqual(values, values);
                    NotEqual(values, values);
                }
            }
            """;
        await CSharpAnalyzerVerifier<CollectionNotEqualAnalyzer>.VerifyAnalyzerAsync(source);
    }
}
