using Microsoft.CodeAnalysis.Testing;
using NextUnit.Analyzers.Analyzers;
using NextUnit.Analyzers.Tests.Verifiers;
using Xunit;

namespace NextUnit.Analyzers.Tests;

public class ClassDataSourceAccessibilityAnalyzerTests
{
    private const string RowSourceBody = @"
        public System.Collections.Generic.IEnumerator<object[]> GetEnumerator()
        {
            yield return new object[] { 1 };
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
";

    private const string ValueSourceBody = @"
        public System.Collections.Generic.IEnumerator<int> GetEnumerator()
        {
            yield return 1;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
";

    private static DiagnosticResult Expected(string typeName) =>
        CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>
            .Diagnostic("NU0022")
            .WithLocation(0)
            .WithArguments(typeName);

    [Fact]
    public async Task PrivateNestedClassDataSource_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [{|#0:ClassDataSource<Rows>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Rows"));
    }

    [Fact]
    public async Task PublicSourceNestedInPrivateType_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private static class Container
    {
        public sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
        {" + RowSourceBody + @"        }
    }

    [Test]
    [{|#0:ClassDataSource<Container.Rows>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Container.Rows"));
    }

    [Fact]
    public async Task FileLocalClassDataSource_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

file sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
{" + RowSourceBody + @"}

public class Tests
{
    [Test]
    [{|#0:ClassDataSource<Rows>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Rows"));
    }

    [Fact]
    public async Task SourceWithInaccessibleTypeArgument_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Secret
    {
    }

    public sealed class Rows<T> : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [{|#0:ClassDataSource<Rows<Secret>>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Rows<Tests.Secret>"));
    }

    [Fact]
    public async Task ProtectedSourceOnBase_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class TestBase
{
    protected sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }
}

public class Tests : TestBase
{
    [Test]
    [{|#0:ClassDataSource<Rows>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("TestBase.Rows"));
    }

    [Fact]
    public async Task CombinedSources_ReportsOnlyTheUnreachableArgumentAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    public sealed class Visible : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    private sealed class Hidden : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [{|#0:ClassDataSource<Visible, Hidden>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Hidden"));
    }

    [Fact]
    public async Task CombinedSources_ReportsEachUnreachableArgumentAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class First : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    private sealed class Second : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [{|#0:ClassDataSource<First, Second>|}]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.First"),
            Expected("Tests.Second"));
    }

    [Fact]
    public async Task PrivateNestedValuesFromSource_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Values : System.Collections.Generic.IEnumerable<int>
    {" + ValueSourceBody + @"    }

    [Test]
    public void TestMethod([{|#0:ValuesFrom<Values>|}] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Values"));
    }

    [Fact]
    public async Task InternalValuesFromSource_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

internal sealed class Values : System.Collections.Generic.IEnumerable<int>
{" + ValueSourceBody + @"}

public class Tests
{
    [Test]
    public void TestMethod([ValuesFrom<Values>] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task InternalNestedClassDataSource_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    internal sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [ClassDataSource<Rows>]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task TopLevelClassDataSource_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
{" + RowSourceBody + @"}

public class Tests
{
    [Test]
    [ClassDataSource<Rows>(Shared = SharedType.PerClass)]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task UnresolvedSourceType_ReportsOnlyTheCompilerErrorAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    [Test]
    [ClassDataSource<{|#0:Undefined|}>]
    public void TestMethod(int value)
    {
    }
}";

        var missingType = DiagnosticResult
            .CompilerError("CS0246")
            .WithLocation(0)
            .WithArguments("Undefined");

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source, missingType);
    }

    [Fact]
    public async Task UnresolvedTypeArgument_ReportsOnlyTheCompilerErrorAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    public sealed class Rows<T> : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [ClassDataSource<Rows<{|#0:Undefined|}>>]
    public void TestMethod(int value)
    {
    }
}";

        var missingType = DiagnosticResult
            .CompilerError("CS0246")
            .WithLocation(0)
            .WithArguments("Undefined");

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source, missingType);
    }

    [Fact]
    public async Task ValuesFromMember_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;
using System.Collections.Generic;

public class Tests
{
    private static IEnumerable<int> Values => new[] { 1 };

    [Test]
    public void TestMethod([ValuesFromMember(nameof(Values))] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task PublicSourceInReferencedAssembly_NoDiagnosticAsync()
    {
        var library = """
            using System.Collections.Generic;

            public sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator()
                {
                    yield return new object[] { 1 };
                }

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            }
            """;

        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [ClassDataSource<Rows>]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerWithLibraryAsync(
            source,
            library);
    }

    [Fact]
    public async Task InternalSourceInAssemblyGrantingAccess_NoDiagnosticAsync()
    {
        var library = """
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;

            [assembly: InternalsVisibleTo("TestProject")]

            internal sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator()
                {
                    yield return new object[] { 1 };
                }

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            }
            """;

        var source = """
            using NextUnit;

            public class Tests
            {
                [Test]
                [ClassDataSource<Rows>]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerWithLibraryAsync(
            source,
            library);
    }

    [Fact]
    public async Task ProtectedSourceOnBaseInReferencedAssembly_ReportsDiagnosticAsync()
    {
        var library = """
            using System.Collections.Generic;

            public class TestBase
            {
                protected sealed class Rows : IEnumerable<object[]>
                {
                    public IEnumerator<object[]> GetEnumerator()
                    {
                        yield return new object[] { 1 };
                    }

                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                }
            }
            """;

        var source = """
            using NextUnit;

            public class Tests : TestBase
            {
                [Test]
                [{|#0:ClassDataSource<Rows>|}]
                public void TestMethod(int value)
                {
                }
            }
            """;

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerWithLibraryAsync(
            source,
            library,
            Expected("TestBase.Rows"));
    }

    [Fact]
    public async Task UnreachableSourceWithoutTestAttribute_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [ClassDataSource<Rows>]
    public void NotATest(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromLosingToInlineValues_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Values : System.Collections.Generic.IEnumerable<int>
    {" + ValueSourceBody + @"    }

    [Test]
    public void TestMethod([Values(1, 2), ValuesFrom<Values>] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromBehindNamelessValuesFromMember_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Values : System.Collections.Generic.IEnumerable<int>
    {" + ValueSourceBody + @"    }

    [Test]
    public void TestMethod([ValuesFromMember(""""), {|#0:ValuesFrom<Values>|}] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Values"));
    }

    [Fact]
    public async Task ValuesFromBehindNestedLookalikeValues_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

namespace NextUnit
{
    public static class Container
    {
        public sealed class ValuesAttribute : System.Attribute
        {
            public ValuesAttribute(params object?[] values)
            {
            }
        }

        public sealed class ValuesFromMemberAttribute : System.Attribute
        {
            public ValuesFromMemberAttribute(string memberName)
            {
            }
        }
    }
}

public class Tests
{
    private sealed class Values : System.Collections.Generic.IEnumerable<int>
    {" + ValueSourceBody + @"    }

    [Test]
    public void TestMethod(
        [Container.Values(1), {|#0:ValuesFrom<Values>|}] int first,
        [Container.ValuesFromMember(""Nope""), {|#1:ValuesFrom<Values>|}] int second)
    {
    }
}";

        var onFirst = CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>
            .Diagnostic("NU0022")
            .WithLocation(0)
            .WithArguments("Tests.Values");
        var onSecond = CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>
            .Diagnostic("NU0022")
            .WithLocation(1)
            .WithArguments("Tests.Values");

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            onFirst,
            onSecond);
    }

    [Fact]
    public async Task NestedLookalikeClassDataSource_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

namespace NextUnit
{
    public static class Container
    {
        public sealed class ClassDataSourceAttribute<T> : System.Attribute
        {
        }
    }
}

public class Tests
{
    private sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [Container.ClassDataSource<Rows>]
    public void TestMethod(int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ClassDataSourceShadowedByParameterValues_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Rows : System.Collections.Generic.IEnumerable<object[]>
    {" + RowSourceBody + @"    }

    [Test]
    [ClassDataSource<Rows>]
    public void TestMethod([Values(1, 2)] int value)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ValuesFromBesideAnotherParametersValues_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    private sealed class Rows : System.Collections.Generic.IEnumerable<int>
    {" + ValueSourceBody + @"    }

    [Test]
    public void TestMethod([Values(1, 2)] int first, [{|#0:ValuesFrom<Rows>|}] int second)
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(
            source,
            Expected("Tests.Rows"));
    }

    [Fact]
    public async Task NoDataSourceAttribute_NoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    [Test]
    public void TestMethod()
    {
    }
}";

        await CSharpAnalyzerVerifier<ClassDataSourceAccessibilityAnalyzer>.VerifyAnalyzerAsync(source);
    }
}
