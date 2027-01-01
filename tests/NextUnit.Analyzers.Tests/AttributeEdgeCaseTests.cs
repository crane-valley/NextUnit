using NextUnit.Analyzers.Analyzers;
using NextUnit.Analyzers.Tests.Verifiers;
using Xunit;

namespace NextUnit.Analyzers.Tests;

public sealed class AttributeEdgeCaseTests
{
    [Fact]
    public async Task AssertionTask_RejectsDiscardedAndNestedTasksAsync()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using NextUnit;
            public class T
            {
                public static Task<Task> Nested() => Task.FromResult(Task.CompletedTask);
                public async Task Check()
                {
                    Assert.DoesNotThrow({|#0:() => Task.Delay(1)|});
                    Assert.Throws<Exception>({|#1:async () => await Task.Delay(1)|});
                    await Assert.DoesNotThrowAsync({|#2:() => Nested()|});
                    await Assert.ThrowsAsync<Exception>({|#3:Nested|});
                    await Assert.DoesNotThrowAsync({|#4:async () => { await Nested(); }|});
                    Assert.ThrowsExactly<Exception>({|#5:async () => await Task.Delay(1)|});
                    await Assert.ThrowsExactlyAsync<Exception>({|#6:Nested|});
                    Assert.ThrowsExactly<Exception>(() => Console.WriteLine(1));
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                    Assert.DoesNotThrow(() => Console.WriteLine(1));
                    await Assert.DoesNotThrowAsync(() => Task.FromResult(1));
                    await Assert.DoesNotThrowAsync(async () => await Task.Delay(1));
                    await Assert.DoesNotThrowAsync(async () => { await Task.WhenAny(Task.CompletedTask); });
                }
            }
            """;
        await CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.VerifyAnalyzerAsync(source,
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(0).WithArguments("DoesNotThrow"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(1).WithArguments("Throws"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(2).WithArguments("DoesNotThrowAsync"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(3).WithArguments("ThrowsAsync"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(4).WithArguments("DoesNotThrowAsync"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(5).WithArguments("ThrowsExactly"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(6).WithArguments("ThrowsExactlyAsync"));
    }

    [Fact]
    public async Task AssertionTask_ChecksEveryDelegateArgumentAsync()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using NextUnit;
            public class T
            {
                public async Task Check(int[] items)
                {
                    Assert.All(items, {|#0:async item => await Task.Delay(item)|});
                    Assert.Collection(items, item => { }, {|#1:async item => await Task.Delay(item)|});
                    Assert.RecordException({|#2:() => Task.Delay(1)|});
                    Assert.Throws<ArgumentException>("name", {|#3:async () => await Task.Delay(1)|});
                    await Assert.AllAsync(items, {|#4:async item => { Task.Delay(item); await Task.Yield(); }|});
                    await Assert.AllAsync(items, async item => await Task.Delay(item));
                    await Assert.RecordExceptionAsync(() => Task.Delay(1));
                    Assert.All(items, item => Console.WriteLine(item));
                }
            }
            """;
        await CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.VerifyAnalyzerAsync(source,
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(0).WithArguments("All"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(1).WithArguments("Collection"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(2).WithArguments("RecordException"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(3).WithArguments("Throws"),
            CSharpAnalyzerVerifier<AssertionTaskAnalyzer>.Diagnostic("NU0024").WithLocation(4).WithArguments("AllAsync"));
    }

    [Fact]
    public async Task AssemblyTimeout_RejectsInvalidValuesAsync()
    {
        const string source = """
            using Deadline = NextUnit.TimeoutAttribute;
            [assembly: {|#0:Deadline(-2)|}]
            """;
        var expected = CSharpAnalyzerVerifier<TimeoutValueAnalyzer>.Diagnostic("NU0006")
            .WithLocation(0).WithArguments(-2);
        await CSharpAnalyzerVerifier<TimeoutValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task Repeat_RequiresAPositiveCountAsync()
    {
        const string source = """
            using NextUnit;
            public class T
            {
                [Test, {|#0:Repeat(0)|}] public void Zero() {}
                [Test, {|#1:Repeat(-1)|}] public void Negative() {}
                [Test, Repeat(1)] public void One() {}
            }
            """;
        var zero = CSharpAnalyzerVerifier<RepeatCountAnalyzer>.Diagnostic("NU0023").WithLocation(0).WithArguments(0);
        var negative = CSharpAnalyzerVerifier<RepeatCountAnalyzer>.Diagnostic("NU0023").WithLocation(1).WithArguments(-1);
        await CSharpAnalyzerVerifier<RepeatCountAnalyzer>.VerifyAnalyzerAsync(source, zero, negative);
    }

    [Fact]
    public async Task Arguments_ExcludeOnlyTheInjectedTokenAsync()
    {
        const string source = """
            using NextUnit;
            using System.Threading;
            public class T
            {
                [Test, Arguments(1)] public void A(int n, CancellationToken token) {}
                [Test, {|#0:Arguments(1, 2)|}] public void B(int n, CancellationToken token) {}
                [Test, Arguments(null)] public void C(object value) {}
                [Test, {|#1:Arguments(null)|}] public void E(object first, object second) {}
                [Test, Arguments((object)null!)] public void D(object value) {}
            }
            """;
        var extra = CSharpAnalyzerVerifier<ArgumentsCountAnalyzer>.Diagnostic("NU0004").WithLocation(0).WithArguments("B", 1, 2);
        var single = CSharpAnalyzerVerifier<ArgumentsCountAnalyzer>.Diagnostic("NU0004").WithLocation(1).WithArguments("E", 2, 1);
        await CSharpAnalyzerVerifier<ArgumentsCountAnalyzer>.VerifyAnalyzerAsync(source, extra, single);
    }

    [Fact]
    public async Task SimilarNames_DoNotMatchFrameworkSymbolsAsync()
    {
        const string source = """
            using NextUnit;
            namespace Other
            {
                public struct CancellationToken {}
                public class RepeatAttribute : System.Attribute { public RepeatAttribute(int count) {} }
                public class TimeoutAttribute : System.Attribute { public TimeoutAttribute(int ms) {} }
                public class T
                {
                    [Test, Repeat(0), Timeout(-1), Arguments(1, null)]
                    public void A(int n, CancellationToken token) {}
                }
            }
            """;
        await CSharpAnalyzerVerifier<ArgumentsCountAnalyzer>.VerifyAnalyzerAsync(source);
        await CSharpAnalyzerVerifier<RepeatCountAnalyzer>.VerifyAnalyzerAsync(source);
        await CSharpAnalyzerVerifier<TimeoutValueAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task NullParamsArrays_AreEmptyAsync()
    {
        const string dependency = "using NextUnit; public class T { [Test, DependsOn(null!)] public void A() {} }";
        await CSharpAnalyzerVerifier<DependsOnAnalyzer>.VerifyAnalyzerAsync(dependency);
        const string matrix = """
            using NextUnit;
            public class T
            {
                [Test, {|#0:MatrixExclusion(null!)|}] public void A([Matrix(1)] int n) {}
            }
            """;
        var empty = CSharpAnalyzerVerifier<MatrixExclusionAnalyzer>.Diagnostic("NU0008").WithLocation(0).WithArguments(0, 1);
        await CSharpAnalyzerVerifier<MatrixExclusionAnalyzer>.VerifyAnalyzerAsync(matrix, empty);
    }
}
