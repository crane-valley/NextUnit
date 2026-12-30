using Microsoft.CodeAnalysis.Testing;
using NextUnit.Analyzers.Analyzers;
using NextUnit.Analyzers.Tests.Verifiers;
using Xunit;

namespace NextUnit.Analyzers.Tests;

public class TestDataMemberAnalyzerTests
{
    [Fact]
    public async Task TestDataWithExistingStaticProperty_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithNonExistentMember_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [TestData("NonExistentMember")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(6, 6, 6, 35)
            .WithArguments("NonExistentMember", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithInstanceProperty_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(9, 6, 9, 27)
            .WithArguments("TestCases", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithPrivateStaticMember_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithProtectedStaticMember_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                protected static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithPrivateStaticMemberShadowedByParameterValues_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod([Values(1, 2)] int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithPrivateNestedMemberTypeShadowedByParameterValues_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static class Fixtures
                {
                    public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
                }

                [Test]
                [TestData("TestCases", MemberType = typeof(Fixtures))]
                public void TestMethod([Values(1, 2)] int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromMemberBesideAnotherParametersValues_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static IEnumerable<int> Numbers => new[] { 1 };

                [Test]
                public void TestMethod([Values(1, 2)] int first, [{|#0:ValuesFromMember("Numbers")|}] int second)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("Numbers", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithMissingMemberShadowedByParameterValues_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [{|#0:TestData("Missing")|}]
                public void TestMethod([Values(1, 2)] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Missing", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithInternalStaticMember_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            internal static class Fixtures
            {
                internal static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Tests
            {
                [Test]
                [TestData("TestCases", MemberType = typeof(Fixtures))]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithMemberInPrivateNestedType_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static class Fixtures
                {
                    public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
                }

                [Test]
                [{|#0:TestData("TestCases", MemberType = typeof(Fixtures))|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Fixtures", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithPrivateGetterProperty_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<object[]> TestCases { private get; set; } =
                    new[] { new object[] { 1 } };

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithInaccessibleTypeArgument_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public static class Fixtures<T>
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Tests
            {
                private sealed class Secret
                {
                }

                [Test]
                [{|#0:TestData("TestCases", MemberType = typeof(Fixtures<Secret>))|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Fixtures", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithPrivateCancellableBareTask_ReportsAccessibilityAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading;
            using System.Threading.Tasks;

            public class Tests
            {
                private static Task Rows(CancellationToken cancellationToken) => Task.CompletedTask;

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberWithPrivateStaticMember_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static IEnumerable<int> Values => new[] { 1, 2, 3 };

                [Test]
                public void TestMethod([{|#0:ValuesFromMember("Values")|}] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("Values", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithStaticMethod_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<object[]> GetTestCases() => new[] { new object[] { 1 } };

                [Test]
                [TestData("GetTestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromMemberWithExistingMember_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<int> Values => new[] { 1, 2, 3 };

                [Test]
                public void TestMethod([ValuesFromMember("Values")] int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromMemberWithNonExistentMember_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                public void TestMethod([ValuesFromMember("NonExistent")] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(6, 29, 6, 60)
            .WithArguments("NonExistent", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberWithPrivateCancellableOverload_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;

            public class Tests
            {
                private static async IAsyncEnumerable<int> Values(CancellationToken cancellationToken)
                {
                    await Task.Yield();
                    yield return 1;
                }

                [Test]
                public void TestMethod([{|#0:ValuesFromMember("Values")|}] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Values", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithPrivateGenericOverload_BindsNonGenericOverloadAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                private static IEnumerable<object[]> Rows<T>() => new[] { new object[] { 1 } };

                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithGenericOnlyMember_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<object[]> Rows<T>() => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(9, 6, 9, 22)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberWithGenericOnlyMember_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<int> Values<T>() => new[] { 1, 2, 3 };

                [Test]
                public void TestMethod([{|#0:ValuesFromMember("Values")|}] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Values", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithForeignTestDataRowType_DoesNotUnwrapAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace Other
            {
                public sealed class TestDataRow<T>
                {
                }
            }

            public class Tests
            {
                public static IEnumerable<Other.TestDataRow<string>> Rows => [];

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "TestDataRow<string>", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithUnresolvedTypeArgument_ReportsNoAccessibilityDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public static class Fixtures<T>
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class Tests
            {
                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures<{|#0:Missing|}>))]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = DiagnosticResult.CompilerError("CS0246")
            .WithLocation(0)
            .WithArguments("Missing");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithUnresolvedMemberType_ReportsNoAccessibilityDiagnosticAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [{|#1:TestData("Rows", MemberType = typeof({|#0:Missing|}))|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var compilerError = DiagnosticResult.CompilerError("CS0246")
            .WithLocation(0)
            .WithArguments("Missing");
        var notFound = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(1)
            .WithArguments("Rows", "Missing", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, compilerError, notFound);
    }

    [Fact]
    public async Task NoTestDataAttribute_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                public void TestMethod()
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithStaticField_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static readonly object[][] TestCases = new[] { new object[] { 1 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithCompatibleTypedTupleRow_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<TestDataRow<(int, string)>> TestCases => [];

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value, string text)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithIncompatibleTypedRow_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<TestDataRow<string>> TestCases => [];

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("TestCases", "string", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithUserDefinedImplicitConversion_ReportsDiagnosticAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            public sealed class Source
            {
            }

            public sealed class Target
            {
                public static implicit operator Target(Source source) => new();
            }

            public class Tests
            {
                public static IEnumerable<TestDataRow<Source>> TestCases => [];

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(Target value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("TestCases", "Source", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task AsyncReferences_ValidateTheLoadedTupleAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IAsyncEnumerable<TestDataReference<(int, string)>> Rows => throw new System.NotImplementedException();

                [Test, TestData(nameof(Rows))]
                public void Valid(int number, string text) { }

                [Test, {|#0:TestData(nameof(Rows))|}]
                public void Invalid(int number, int text) { }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009").WithLocation(0).WithArguments("Rows", "(int, string)", "Invalid");
        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithNestedTupleConversion_ReportsDiagnosticAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Tests
            {
                public static IEnumerable<TestDataRow<((int, int), string)>> TestCases => [];

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod((long, long) pair, string label)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("TestCases", "((int, int), string)", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ClassDataSourceWithIncompatibleTypedTupleRow_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            public sealed class Rows : IEnumerable<TestDataRow<(int, string)>>
            {
                public IEnumerator<TestDataRow<(int, string)>> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class Tests
            {
                [Test]
                [{|#0:ClassDataSource<Rows>|}]
                public void TestMethod(int value, int other)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "(int, string)", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ClassDataSourceWithUnresolvedTypeArgument_ReportsOnlyTheCompilerErrorAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            public sealed class Rows<T> : IEnumerable<TestDataRow<(int, string)>>
            {
                public IEnumerator<TestDataRow<(int, string)>> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class Tests
            {
                [Test]
                [ClassDataSource<{|#0:Missing|}>]
                public void TestMethod(int value, int other)
                {
                }
            }
            """;

        var compilerError = DiagnosticResult.CompilerError("CS0246")
            .WithLocation(0)
            .WithArguments("Missing");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, compilerError);
    }

    [Fact]
    public async Task TestDataWithCancellableAsyncEnumerable_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            using System.Threading;
            using System.Threading.Tasks;

            public class Tests
            {
                public static async IAsyncEnumerable<object[]> Rows(
                    [EnumeratorCancellation] CancellationToken cancellationToken)
                {
                    await Task.Yield();
                    yield return new object[] { 1 };
                }

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithTaskWrappedCollection_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task<IEnumerable<object[]>> Rows() =>
                    Task.FromResult<IEnumerable<object[]>>(new[] { new object[] { 1 } });

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithAsyncEnumerableRowTypeMismatch_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading.Tasks;

            public class Tests
            {
                public static async IAsyncEnumerable<string> Rows()
                {
                    await Task.Yield();
                    yield return "value";
                }

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "string", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithUnsupportedOverloadFirst_BindsParameterlessOverloadAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task Rows(CancellationToken cancellationToken) => Task.CompletedTask;

                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithBareTask_ReportsUnsupportedAwaitableAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task Rows() => Task.CompletedTask;

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0014")
            .WithLocation(0)
            .WithArguments("Rows", "Task");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithCancellableBareTask_ReportsUnsupportedAwaitableAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task Rows(CancellationToken cancellationToken) => Task.CompletedTask;

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0014")
            .WithLocation(0)
            .WithArguments("Rows", "Task");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithCancellableDualInterfaceSource_ReportsDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;
            using System.Threading;

            public sealed class DualRows : IEnumerable<object[]>, IAsyncEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public IAsyncEnumerator<object[]> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
                    throw new System.NotImplementedException();
            }

            public class Tests
            {
                public static DualRows Rows(CancellationToken cancellationToken) => new();

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0021")
            .WithLocation(0)
            .WithArguments("Rows", "DualRows");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDualInterfaceSourceAndNoToken_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;
            using System.Threading;

            public sealed class DualRows : IEnumerable<object[]>, IAsyncEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public IAsyncEnumerator<object[]> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
                    throw new System.NotImplementedException();
            }

            public class Tests
            {
                public static DualRows Rows() => new();

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithSyncSourceOfferingTestDataRow_ValidatesTypedRowAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            public sealed class MixedRows : IEnumerable<object[]>, IEnumerable<TestDataRow<string>>
            {
                IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator<TestDataRow<string>> IEnumerable<TestDataRow<string>>.GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => throw new System.NotImplementedException();
            }

            public class Tests
            {
                public static MixedRows Rows => new();

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "string", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithAsyncSourceOfferingTestDataRow_ValidatesTypedRowAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public sealed class MixedRows : IAsyncEnumerable<object[]>, IAsyncEnumerable<TestDataRow<string>>
            {
                IAsyncEnumerator<object[]> IAsyncEnumerable<object[]>.GetAsyncEnumerator(CancellationToken cancellationToken) =>
                    throw new System.NotImplementedException();
                IAsyncEnumerator<TestDataRow<string>> IAsyncEnumerable<TestDataRow<string>>.GetAsyncEnumerator(CancellationToken cancellationToken) =>
                    throw new System.NotImplementedException();
            }

            public class Tests
            {
                public static MixedRows Rows() => new();

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "string", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithTiedRowTypes_SelectsTheOrdinallyFirstAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            public sealed class Alpha
            {
            }

            public sealed class Beta
            {
            }

            public sealed class TiedRows : IEnumerable<Beta>, IEnumerable<Alpha>
            {
                IEnumerator<Beta> IEnumerable<Beta>.GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator<Alpha> IEnumerable<Alpha>.GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => throw new System.NotImplementedException();
            }

            public class Tests
            {
                public static TiedRows Rows => new();

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("Rows", "Alpha", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithTaskWrappedScalar_ReportsUnsupportedAwaitableAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading.Tasks;

            public class Tests
            {
                public static ValueTask<int> Rows() => new ValueTask<int>(1);

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0014")
            .WithLocation(0)
            .WithArguments("Rows", "ValueTask<int>");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithInheritedStaticMember_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithDerivedInstanceMethodHidingBaseStatic_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases() => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                public new IEnumerable<object[]> TestCases() => new[] { new object[] { 2 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(14, 6, 14, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDerivedInstanceTokenOverloadHidingBaseStatic_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public class TestBase
            {
                public static IAsyncEnumerable<object[]> TestCases(CancellationToken token) => null!;
            }

            public class Tests : TestBase
            {
                public new IAsyncEnumerable<object[]> TestCases(CancellationToken token) => null!;

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(15, 6, 15, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDerivedOptionalParameterOverload_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases() => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                public static IEnumerable<object[]> TestCases(int count = 1) => new[] { new object[] { count } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(14, 6, 14, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDerivedParamsOverload_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases() => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                public static IEnumerable<object[]> TestCases(params int[] counts) => new[] { new object[] { 2 } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(14, 6, 14, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDerivedRequiredParameterOverload_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases() => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                public static IEnumerable<object[]> TestCases(int count) => new[] { new object[] { count } };

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(14, 6, 14, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataHiddenByDerivedEvent_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                public new event EventHandler TestCases
                {
                    add { }
                    remove { }
                }

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(19, 6, 19, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("TestBase", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataHiddenByNestedTypeOnIntermediateBase_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Middle : Root
            {
                public new class TestCases
                {
                }
            }

            public class Tests : Middle
            {
                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(19, 6, 19, 27)
            .WithArguments("TestCases", "Tests", ShadowedBy("Root", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithInaccessibleInternalOnIntermediateBase_ReportsInaccessibleAsync()
    {
        var library = """
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Middle : Root
            {
                internal static new IEnumerable<string> TestCases => new[] { "hidden" };
            }
            """;

        var source = """
            using NextUnit;

            public class Tests : Middle
            {
                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", ShadowedBy("Root", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerWithLibraryAsync(
            source,
            library,
            expected);
    }

    [Fact]
    public async Task TestDataWithInternalOnIntermediateBaseInSameAssembly_BindsIntermediateAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Middle : Root
            {
                internal static new IEnumerable<object[]> TestCases => new[] { new object[] { 2 } };
            }

            public class Tests : Middle
            {
                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithPrivateMemberOnIntermediateBase_ReportsInaccessibleAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Middle : Root
            {
                private static IEnumerable<string> TestCases => new[] { "hidden" };
            }

            public class Tests : Middle
            {
                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", ShadowedBy("Root", "TestCases"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataNamingAnObjectStaticMember_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [TestData("ReferenceEquals")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(6, 6, 6, 33)
            .WithArguments("ReferenceEquals", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberWithInheritedStaticMember_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<int> Values => new[] { 1, 2, 3 };
            }

            public class Tests : TestBase
            {
                [Test]
                public void TestMethod([ValuesFromMember("Values")] int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithMemberOnGrandparent_NoDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class TestBase : Root
            {
            }

            public class Tests : TestBase
            {
                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataWithInheritedProtectedMember_ReportsAccessibilityDiagnosticAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                protected static IEnumerable<object[]> TestCases => new[] { new object[] { 1 } };
            }

            public class Tests : TestBase
            {
                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0020")
            .WithLocation(0)
            .WithArguments("TestCases", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithShadowedMember_ValidatesMostDerivedAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class TestBase
            {
                public static IEnumerable<int> TestCases => new[] { 1 };
            }

            public class Tests : TestBase
            {
                public static new IEnumerable<string> TestCases => new[] { "one" };

                [Test]
                [{|#0:TestData("TestCases")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0009")
            .WithLocation(0)
            .WithArguments("TestCases", "string", "TestMethod");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithDerivedTokenOverload_BindsDerivedOverloadAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public class TestBase
            {
                public static IEnumerable<string> TestCases() => new[] { "one" };
            }

            public class Tests : TestBase
            {
                public static IAsyncEnumerable<int> TestCases(CancellationToken token) => null!;

                [Test]
                [TestData("TestCases")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TestDataShadowingABaseDeclaration_NamesTheMemberTypeEscapeHatchAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Fixtures
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
            }

            public class Tests : Fixtures
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(14, 6, 14, 22)
            .WithArguments("Rows", "Tests", ShadowedBy("Fixtures", "Rows"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowedByTwoLevels_NamesTheBindableOneAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Root
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
            }

            public class Middle : Root
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };
            }

            public class Tests : Middle
            {
                public static IEnumerable<object[]> Rows(string name) => new[] { new object[] { 2 } };

                [Test]
                [TestData("Rows")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(19, 6, 19, 22)
            .WithArguments("Rows", "Tests", ShadowedBy("Root", "Rows"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowingAGenericBase_QualifiesTheSuggestedTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Fixtures<T>
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
            }

            public class Tests : Fixtures<int>
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", ShadowedBy("Fixtures<int>", "global::Fixtures<int>", "Rows"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowingANestedBase_QualifiesTheSuggestedTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Outer
            {
                public class Fixtures
                {
                    public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
                }
            }

            public class Tests : Outer.Fixtures
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", ShadowedBy("Fixtures", "global::Outer.Fixtures", "Rows"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowingANamespacedBase_QualifiesTheSuggestedTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace Fixtures.Library
            {
                public class Shared
                {
                    public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
                }
            }

            public class Tests : Fixtures.Library.Shared
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", ShadowedBy("Shared", "global::Fixtures.Library.Shared", "Rows"));

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithTokenOnPlainSynchronousSource_ReportsSyncSourceAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public class Tests
            {
                public static IEnumerable<int> Rows(CancellationToken token) => new[] { 1 };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0021")
            .WithLocation(0)
            .WithArguments("Rows", "IEnumerable<int>");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithTokenOnScalarReturn_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading;

            public class Tests
            {
                public static int Rows(CancellationToken token) => 1;

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithTokenOnVoidReturn_ReportsNotFoundAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading;

            public class Tests
            {
                public static void Rows(CancellationToken token)
                {
                }

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberWithUnsupportedAwaitable_ReportsUnsupportedAwaitableAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task Values() => Task.CompletedTask;

                [Test]
                public void TestMethod([{|#0:ValuesFromMember("Values")|}] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0014")
            .WithLocation(0)
            .WithArguments("Values", "Task");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowingAnUnsupportedAwaitableBase_OmitsTheHintAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading.Tasks;

            public class Fixtures
            {
                public static Task Rows() => Task.CompletedTask;
            }

            public class Tests : Fixtures
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithBareTaskMember_StillReportsUnsupportedAwaitableAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading.Tasks;

            public class Tests
            {
                public static Task Rows() => Task.CompletedTask;

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0014")
            .WithLocation(0)
            .WithArguments("Rows", "Task");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataShadowingASyncReturningTokenBase_OmitsTheHintAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public class Fixtures
            {
                public static IEnumerable<int> Rows(CancellationToken token) => new[] { 1 };
            }

            public class Tests : Fixtures
            {
                public static IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [{|#0:TestData("Rows")|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Rows", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ValuesFromMemberShadowingATokenTakingBase_OmitsTheHintAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            public class Fixtures
            {
                public static IEnumerable<int> Values(CancellationToken token) => new[] { 1 };
            }

            public class Tests : Fixtures
            {
                public static IEnumerable<int> Values(int count) => new[] { count };

                [Test]
                public void TestMethod([{|#0:ValuesFromMember("Values")|}] int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithLocation(0)
            .WithArguments("Values", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task TestDataWithNoBaseDeclaration_OmitsTheEscapeHatchHintAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            public class Fixtures
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
            }

            public class Tests : Fixtures
            {
                [Test]
                [TestData("Rowz")]
                public void TestMethod(int value)
                {
                }
            }
            """;

        var expected = CSharpAnalyzerVerifier<TestDataMemberAnalyzer>
            .Diagnostic("NU0003")
            .WithSpan(12, 6, 12, 22)
            .WithArguments("Rowz", "Tests", "");

        await CSharpAnalyzerVerifier<TestDataMemberAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    private static string ShadowedBy(string declaringType, string memberName) =>
        ShadowedBy(declaringType, $"global::{declaringType}", memberName);

    private static string ShadowedBy(string readableName, string typeOfOperand, string memberName) =>
        $". Type '{readableName}' also declares '{memberName}', but only the nearest type " +
        $"declaring that name is used; set MemberType = typeof({typeOfOperand}) to bind it directly";
}
