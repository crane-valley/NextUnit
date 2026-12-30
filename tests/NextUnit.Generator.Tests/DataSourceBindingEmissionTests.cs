using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NextUnit.Generator.Tests;

public class DataSourceBindingEmissionTests
{
    [Fact]
    public async Task ClassReferenceIndexWithBothProtocols_NamesTheSynchronousReaderAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public class Index : IEnumerable<TestDataReference<int>>, IAsyncEnumerable<TestDataReference<int>>
            {
                public IEnumerator<TestDataReference<int>> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => throw new System.NotSupportedException();
                public IAsyncEnumerator<TestDataReference<int>> GetAsyncEnumerator(CancellationToken token = default) =>
                    throw new System.NotSupportedException();
            }

            public class DataTests
            {
                [Test, ClassDataSource<Index>]
                public void Consumes(int value) { }
            }
            """;
        var registry = await GenerateRegistryAsync(source);
        Assert.Contains("DataSourceAdapter.FromEnumerable<global::NextUnit.TestDataReference<int>>", registry);
        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task ReferenceIndexWithAnAliasOnlyInput_RejectsUntypedFallbackAsync()
    {
        const string source = """
            extern alias Aliased;
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Entry = NextUnit.TestDataReference<Aliased::Fixtures.AliasedRow>;

            namespace TestProject;

            public sealed class Index : IEnumerable<Entry>
            {
                public IEnumerator<Entry> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => throw new System.NotSupportedException();
            }

            public class DataTests
            {
                public static Index Rows => new();
                public static Task<Index> Load() => Task.FromResult(Rows);

                [Test, TestData(nameof(Rows))]
                public void Member(object value) { }

                [Test, TestData(nameof(Load))]
                public void Wrapped(object value) { }

                [Test, ClassDataSource<Index>]
                public void FromClass(object value) { }
            }
            """;

        var token = TestContext.Current.CancellationToken;
        MetadataReference[] references = [Reference(await CompileDualRowsAssemblyAsync(), "Aliased")];
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, references);
        var result = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, token).GetRunResult();
        var errors = result.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(3, errors.Length);
        Assert.All(errors, diagnostic =>
        {
            Assert.Equal("NEXTUNIT016", diagnostic.Id);
            Assert.Contains("AliasedRow", diagnostic.GetMessage());
        });
        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task PublicMember_EmitsDirectAccessAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains("DataSourceProvider = static () => (object?)global::TestProject.DataTests.Rows", registry);
    }

    [Fact]
    public async Task InternalMember_EmitsDirectAccessAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                internal static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains("DataSourceProvider = static () => (object?)global::TestProject.DataTests.Rows", registry);
    }

    [Fact]
    public async Task PrivateMember_EmitsNoProviderAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains("DataSourceName = \"Rows\",", registry);
        Assert.Contains("DataSourceProvider = null,", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrivateReferenceIndex_BlocksReflectionEvenWithoutAnalyzersAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static IEnumerable<TestDataReference<int>> Rows => [];

                [Test, TestData(nameof(Rows))]
                public void Consumes(int value) { }
            }
            """;

        var registry = await GenerateRegistryAsync(source);
        Assert.Contains("DataSourceProvider = static () => throw new global::System.InvalidOperationException(", registry);
        Assert.Contains("NU0020", registry);
        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task PrivateParameterMember_EmitsNoProviderAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static IEnumerable<int> Values => new[] { 1, 2, 3 };

                [Test]
                public void Consumes([ValuesFromMember("Values")] int value)
                {
                }
            }
            """);

        Assert.Contains("MemberProvider = null,", registry);
        Xunit.Assert.DoesNotContain("DataTests.Values", registry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellableDualInterfaceMember_EmitsNoProviderAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public sealed class DualRows : IEnumerable<object[]>, IAsyncEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public IAsyncEnumerator<object[]> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
                    throw new System.NotImplementedException();
            }

            public class DataTests
            {
                public static DualRows Rows(CancellationToken cancellationToken) => new();

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains("DataSourceProvider = null,", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrivateMemberType_EmitsNoTypeReferenceAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static class Fixtures
                {
                    public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
                }

                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("DataSourceName = \"Rows\",", registry);

        Xunit.Assert.DoesNotContain("typeof(global::TestProject.DataTests.Fixtures)", registry, StringComparison.Ordinal);
        Assert.Contains("DataSourceType = typeof(global::TestProject.DataTests),", registry);

        Assert.Contains("DataSourceProvider = static () => throw new global::System.InvalidOperationException(", registry);
        Assert.Contains("is not accessible from the generated test registry", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task ShadowedPrivateMemberType_EmitsNoDescriptorAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static class Fixtures
                {
                    public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
                }

                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes([Values(1, 2)] int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("new global::NextUnit.Internal.CombinedDataSourceDescriptor", registry);
        Xunit.Assert.DoesNotContain("DataSourceName = \"Rows\",", registry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("Fixtures", registry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("is not accessible from the generated test registry", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task PrivateMemberTypeOnParameterSource_EmitsNoTypeReferenceAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static class Fixtures
                {
                    public static IEnumerable<int> Values => new[] { 1, 2, 3 };
                }

                [Test]
                public void Consumes([ValuesFromMember("Values", MemberType = typeof(Fixtures))] int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Xunit.Assert.DoesNotContain("typeof(global::TestProject.DataTests.Fixtures)", registry, StringComparison.Ordinal);
        Assert.Contains("MemberType = typeof(global::TestProject.DataTests), ", registry);
        Assert.Contains("MemberProvider = static () => throw new global::System.InvalidOperationException(", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task PrivateMemberTypeCollidingWithTestClassMember_DoesNotBindTheTestClassMemberAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private static class Fixtures
                {
                    public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                    public static IEnumerable<int> Values => new[] { 1 };
                }

                public static IEnumerable<object[]> Rows => new[] { new object[] { 99 } };

                public static IEnumerable<int> Values => new[] { 99 };

                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes(int value)
                {
                }

                [Test]
                public void ConsumesParameter([ValuesFromMember("Values", MemberType = typeof(Fixtures))] int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Xunit.Assert.DoesNotContain("global::TestProject.DataTests.Rows", registry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("global::TestProject.DataTests.Values", registry, StringComparison.Ordinal);
        Assert.Contains("DataSourceProvider = static () => throw new global::System.InvalidOperationException(", registry);
        Assert.Contains("MemberProvider = static () => throw new global::System.InvalidOperationException(", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task InternalMemberType_EmitsTypeReferenceAsync()
    {
        const string source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            internal static class Fixtures
            {
                internal static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests
            {
                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("DataSourceType = typeof(global::TestProject.Fixtures),", registry);
        Assert.Contains("DataSourceProvider = static () => (object?)global::TestProject.Fixtures.Rows", registry);
        Assert.Contains("typeof(global::TestProject.Fixtures))]", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task InheritedMember_EmitsAccessQualifiedByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests : DataTestsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("DataSourceProvider = static () => (object?)global::TestProject.DataTestsBase.Rows", registry);
        Assert.Contains("DataSourceType = typeof(global::TestProject.DataTests),", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task InheritedParameterMember_EmitsAccessQualifiedByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<int> Values => new[] { 1, 2, 3 };
            }

            public class DataTests : DataTestsBase
            {
                [Test]
                public void Consumes([ValuesFromMember("Values")] int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("MemberProvider = static () => (object?)global::TestProject.DataTestsBase.Values", registry);
        Assert.Contains("MemberType = typeof(global::TestProject.DataTests),", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    // Generators cannot see each other's output, so the added member is missing from this compilation.
    [Fact]
    public async Task InheritedMember_IsNotCapturedByAConcurrentGeneratorAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public partial class DataTests : DataTestsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("DataSourceProvider = static () => (object?)global::TestProject.DataTestsBase.Rows", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, ConcurrentlyGeneratedRows);
    }

    [Fact]
    public async Task InheritedParameterMember_IsNotCapturedByAConcurrentGeneratorAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<int> Values => new[] { 1, 2, 3 };
            }

            public partial class DataTests : DataTestsBase
            {
                [Test]
                public void Consumes([ValuesFromMember("Values")] int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("MemberProvider = static () => (object?)global::TestProject.DataTestsBase.Values", registry);
        Xunit.Assert.DoesNotContain("DataTests.Values", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, ConcurrentlyGeneratedValues);
    }

    [Fact]
    public async Task InheritedProtectedMember_EmitsNoProviderAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                protected static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests : DataTestsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains("DataSourceName = \"Rows\",", registry);
        Assert.Contains("DataSourceProvider = null,", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DerivedMethodHidingInheritedProperty_EmitsNoProviderAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests : DataTestsBase
            {
                public static new IEnumerable<object[]> Rows(int count) => new[] { new object[] { count } };

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("DataSourceProvider = null,", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task DerivedTokenOverload_ShadowsInheritedParameterlessMemberAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public class DataTestsBase
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
            }

            public class DataTests : DataTestsBase
            {
                public static async IAsyncEnumerable<object[]> Rows(CancellationToken token)
                {
                    await System.Threading.Tasks.Task.Yield();
                    yield return new object[] { 2 };
                }

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("AsyncDataSourceProvider = static ct =>", registry);
        Assert.Contains("global::TestProject.DataTests.Rows(ct)", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows()", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task SingleAsyncEnumerableArm_LeavesTheRowTypeInferredAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public class DataTests
            {
                public static async IAsyncEnumerable<object[]> Rows()
                {
                    await System.Threading.Tasks.Task.Yield();
                    yield return new object[] { 1 };
                }

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("FromAsyncEnumerableAsync(global::TestProject.DataTests.Rows()", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task MultipleAsyncEnumerableArms_NameTheSelectedRowTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public sealed class DualRows : IAsyncEnumerable<object[]>, IAsyncEnumerable<TestDataRow<int>>
            {
                IAsyncEnumerator<object[]> IAsyncEnumerable<object[]>.GetAsyncEnumerator(CancellationToken cancellationToken) =>
                    Untyped().GetAsyncEnumerator(cancellationToken);

                IAsyncEnumerator<TestDataRow<int>> IAsyncEnumerable<TestDataRow<int>>.GetAsyncEnumerator(CancellationToken cancellationToken) =>
                    Typed().GetAsyncEnumerator(cancellationToken);

                private static async IAsyncEnumerable<object[]> Untyped()
                {
                    await System.Threading.Tasks.Task.Yield();
                    yield return new object[] { 1 };
                }

                private static async IAsyncEnumerable<TestDataRow<int>> Typed()
                {
                    await System.Threading.Tasks.Task.Yield();
                    yield return new TestDataRow<int>(2);
                }
            }

            public class DataTests
            {
                public static DualRows Rows() => new DualRows();

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "FromAsyncEnumerableAsync<global::NextUnit.TestDataRow<int>>(global::TestProject.DataTests.Rows()",
            registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task TaskWrappedSource_LeavesTheCollectionTypeInferredAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading.Tasks;

            namespace TestProject;

            public class DataTests
            {
                public static Task<IEnumerable<object[]>> Rows() =>
                    Task.FromResult<IEnumerable<object[]>>(new[] { new object[] { 1 } });

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains("FromTaskAsync(global::TestProject.DataTests.Rows(), ct)", registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task MultipleTaskWrappedArms_ReadTheSelectedRowTypeAsync()
    {
        var source = $$"""
            using NextUnit;
            using System.Threading.Tasks;

            namespace TestProject;

            {{DualRowsDeclaration}}

            public class DataTests
            {
                public static Task<DualRows> Rows() => Task.FromResult(new DualRows());

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "FromTaskAsync(global::TestProject.DataTests.Rows(), static rows => " +
            "global::NextUnit.Internal.DataSourceAdapter.FromEnumerable" +
            "<global::NextUnit.TestDataRow<int>>(rows), ct)",
            registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task MultipleValueTaskWrappedArms_ReadTheSelectedRowTypeAsync()
    {
        var source = $$"""
            using NextUnit;
            using System.Threading.Tasks;

            namespace TestProject;

            {{DualRowsDeclaration}}

            public class DataTests
            {
                public static ValueTask<DualRows> Rows() => new ValueTask<DualRows>(new DualRows());

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "FromTaskAsync((global::TestProject.DataTests.Rows()).AsTask(), static rows => " +
            "global::NextUnit.Internal.DataSourceAdapter.FromEnumerable" +
            "<global::NextUnit.TestDataRow<int>>(rows), ct)",
            registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task MultipleTaskWrappedArmsWithAnAliasOnlyRowType_KeepsTheDirectReadAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;
            using System.Threading.Tasks;

            namespace TestProject;

            public class DataTests
            {
                public static Task<Aliased::Fixtures.DualRows> Rows() =>
                    Task.FromResult(new Aliased::Fixtures.DualRows());

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileDualRowsAssemblyAsync(), "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("FromTaskAsync(global::TestProject.DataTests.Rows(), ct)", registry);
        Xunit.Assert.DoesNotContain("DataSourceAdapter.FromEnumerable", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task MultipleSyncArmsWithAnErrorObsoleteRowType_KeepsTheDirectReadAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class DataTests
            {
                public static Fixtures.RetiredDualRows Rows() => new Fixtures.RetiredDualRows();

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var references = await CompileRetiredRowTypeReferencesAsync();

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains(
            "DataSourceProvider = static () => (object?)global::TestProject.DataTests.Rows()",
            registry);
        Xunit.Assert.DoesNotContain("DataSourceAdapter.FromEnumerable", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task MultipleTaskWrappedArmsWithAnErrorObsoleteRowType_KeepsTheDirectReadAsync()
    {
        var source = """
            using NextUnit;
            using System.Threading.Tasks;

            namespace TestProject;

            public class DataTests
            {
                public static Task<Fixtures.RetiredDualRows> Rows() =>
                    Task.FromResult(new Fixtures.RetiredDualRows());

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var references = await CompileRetiredRowTypeReferencesAsync();

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("FromTaskAsync(global::TestProject.DataTests.Rows(), ct)", registry);
        Xunit.Assert.DoesNotContain("DataSourceAdapter.FromEnumerable", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task MultipleSyncEnumerableArms_ReadTheSelectedRowTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public sealed class DualRows : IEnumerable<object[]>, IEnumerable<TestDataRow<int>>
            {
                IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() =>
                    ((IEnumerable<object[]>)new[] { new object[] { 1 } }).GetEnumerator();

                IEnumerator<TestDataRow<int>> IEnumerable<TestDataRow<int>>.GetEnumerator() =>
                    ((IEnumerable<TestDataRow<int>>)new[] { new TestDataRow<int>(2) }).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() =>
                    new[] { new object[] { 1 } }.GetEnumerator();
            }

            public class DataTests
            {
                public static DualRows Rows() => new DualRows();

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "DataSourceProvider = static () => global::NextUnit.Internal.DataSourceAdapter" +
            ".FromEnumerable<global::NextUnit.TestDataRow<int>>(global::TestProject.DataTests.Rows())",
            registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task ClassDataSourceWithTwoArms_ReadsTheSelectedRowTypeAsync()
    {
        var source = $$"""
            using NextUnit;

            namespace TestProject;

            {{DualRowsDeclaration}}

            public class DataTests
            {
                [Test]
                [ClassDataSource<DualRows>]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "DataSourceRowReaders = new global::NextUnit.Internal.DataSourceRowReaderDelegate?[] " +
            "{ static source => global::NextUnit.Internal.DataSourceAdapter.FromEnumerable" +
            "<global::NextUnit.TestDataRow<int>>" +
            "((global::System.Collections.Generic.IEnumerable<global::NextUnit.TestDataRow<int>>)source) }",
            registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task ClassDataSourceWithOneArm_KeepsTheDirectReadAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() =>
                    ((IEnumerable<object[]>)new[] { new object[] { 1 } }).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [ClassDataSource<Rows>]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Xunit.Assert.DoesNotContain("DataSourceRowReaders", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Theory]
    [InlineData("DualRows, Rows", "{ static source => global::NextUnit", ")source), null }")]
    [InlineData("Rows, DualRows", "{ null, static source => global::NextUnit", ")source) }")]
    public async Task ClassDataSourcesWithOneAmbiguousArm_AlignTheReadersWithTheTypesAsync(
        string typeArguments,
        string expectedPrefix,
        string expectedSuffix)
    {
        var source = $$"""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            {{DualRowsDeclaration}}

            public sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() =>
                    ((IEnumerable<object[]>)new[] { new object[] { 1 } }).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [ClassDataSource<{{typeArguments}}>]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains($"DataSourceRowReaders = new global::NextUnit.Internal.DataSourceRowReaderDelegate?[] {expectedPrefix}", registry);
        Assert.Contains(expectedSuffix, registry);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task ClassDataSourceWithAnAliasOnlyRowType_KeepsTheDirectReadAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public sealed class LocalDualRows :
                IEnumerable<Aliased::Fixtures.AliasedRow>,
                IEnumerable<object[]>
            {
                IEnumerator<Aliased::Fixtures.AliasedRow>
                    IEnumerable<Aliased::Fixtures.AliasedRow>.GetEnumerator() =>
                    ((IEnumerable<Aliased::Fixtures.AliasedRow>)
                        new[] { new Aliased::Fixtures.AliasedRow() }).GetEnumerator();

                IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() =>
                    ((IEnumerable<object[]>)new[] { new object[] { 1 } }).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() =>
                    new[] { new object[] { 1 } }.GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [ClassDataSource<LocalDualRows>]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileDualRowsAssemblyAsync(), "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Xunit.Assert.DoesNotContain("DataSourceRowReaders", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task SingleSyncEnumerableArm_KeepsTheDirectReadAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "DataSourceProvider = static () => (object?)global::TestProject.DataTests.Rows()",
            registry);
        Xunit.Assert.DoesNotContain("DataSourceAdapter.FromEnumerable", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task MultipleSyncArmsWithAnAliasOnlyRowType_KeepsTheDirectReadAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests
            {
                public static Aliased::Fixtures.DualRows Rows() => new Aliased::Fixtures.DualRows();

                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileDualRowsAssemblyAsync(), "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains(
            "DataSourceProvider = static () => (object?)global::TestProject.DataTests.Rows()",
            registry);
        Xunit.Assert.DoesNotContain("DataSourceAdapter.FromEnumerable", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task UnreachableMemberTypeOverReachableBase_QualifiesTheAsyncAccessByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;

            namespace TestProject;

            public class PublicRowsBase
            {
                public static async IAsyncEnumerable<object[]> Rows()
                {
                    await System.Threading.Tasks.Task.Yield();
                    yield return new object[] { 1 };
                }
            }

            public class DataTests
            {
                private class PrivateFixtures : PublicRowsBase
                {
                }

                [Test]
                [TestData("Rows", MemberType = typeof(PrivateFixtures))]
                public void Consumes(int value)
                {
                }
            }
            """;

        var registry = await GenerateRegistryAsync(source);

        Assert.Contains(
            "FromAsyncEnumerableAsync(global::TestProject.PublicRowsBase.Rows()",
            registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows()", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source);
    }

    [Fact]
    public async Task InheritedFromAnAliasOnlyBase_KeepsTheDerivedQualifierAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests : Aliased::Fixtures.RowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileFixtureAssemblyAsync("AliasedFixtures"), "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::TestProject.DataTests.Rows", registry);
        Xunit.Assert.DoesNotContain("global::Fixtures.RowsBase", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task ParameterMemberInheritedFromAnAliasOnlyBase_KeepsTheDerivedQualifierAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests : Aliased::Fixtures.RowsBase
            {
                [Test]
                public void Consumes([ValuesFromMember("Values")] int value)
                {
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileFixtureAssemblyAsync("AliasedFixtures"), "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Xunit.Assert.DoesNotContain("global::Fixtures.RowsBase", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromAnAmbiguouslyNamedBase_KeepsTheDerivedQualifierAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests : Aliased::Fixtures.RowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references =
        [
            Reference(await CompileFixtureAssemblyAsync("AliasedFixtures"), "global", "Aliased"),
            Reference(await CompileFixtureAssemblyAsync("HomonymFixtures")),
        ];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::TestProject.DataTests.Rows", registry);
        Xunit.Assert.DoesNotContain("global::Fixtures.RowsBase", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromABaseAlsoReferencedGlobally_QualifiesByTheDeclaringTypeAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests : Aliased::Fixtures.RowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var image = await CompileFixtureAssemblyAsync("AliasedFixtures");
        MetadataReference[] references = [Reference(image), Reference(image, "Aliased")];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::Fixtures.RowsBase.Rows", registry);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromASourceBaseShadowingAReference_QualifiesByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;
            using System.Collections.Generic;

            namespace Fixtures
            {
                public class RowsBase
                {
                    public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
                }
            }

            namespace TestProject
            {
                public partial class DataTests : global::Fixtures.RowsBase
                {
                    [Test]
                    [TestData("Rows")]
                    public void Consumes(int value)
                    {
                    }
                }
            }
            """;

        MetadataReference[] references = [Reference(await CompileFixtureAssemblyAsync("HomonymFixtures"))];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::Fixtures.RowsBase.Rows", registry);
        Xunit.Assert.DoesNotContain("DataTests.Rows", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, ConcurrentlyGeneratedShadowedRows, references);
    }

    private const string ConcurrentlyGeneratedShadowedRows = """
        using System.Collections.Generic;

        namespace TestProject;

        public partial class DataTests
        {
            public static new IEnumerable<object[]> Rows => new[] { new object[] { 99 } };
        }
        """;

    [Fact]
    public async Task InheritedFromABaseWhoseNamespaceNameIsATypeElsewhere_KeepsTheDerivedQualifierAsync()
    {
        var source = """
            extern alias Aliased;
            using NextUnit;

            namespace TestProject;

            public class DataTests : Aliased::Fixtures.RowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        MetadataReference[] references =
        [
            Reference(await CompileFixtureAssemblyAsync("AliasedFixtures"), "Aliased"),
            Reference(await CompileShadowingTypeAssemblyAsync()),
        ];

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::TestProject.DataTests.Rows", registry);
        Xunit.Assert.DoesNotContain("global::Fixtures.RowsBase", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromABaseClosedOverAnErrorObsoleteType_KeepsTheDerivedQualifierAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class DataTests : Fixtures.ClosedRowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var references = await CompileRetiredFixtureReferencesAsync(ErrorObsoleteAttribute);

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::TestProject.DataTests.Rows", registry);
        Xunit.Assert.DoesNotContain("global::Fixtures.RowsBase<", registry, StringComparison.Ordinal);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromABaseClosedOverAWarningObsoleteType_QualifiesByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class DataTests : Fixtures.ClosedRowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var references = await CompileRetiredFixtureReferencesAsync(WarningObsoleteAttribute);

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::Fixtures.RowsBase<global::Fixtures.Retired>.Rows", registry);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    [Fact]
    public async Task InheritedFromABaseClosedOverANestedObsoleteHomonym_QualifiesByTheDeclaringTypeAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class DataTests : Fixtures.ClosedRowsBase
            {
                [Test]
                [TestData("Rows")]
                public void Consumes(int value)
                {
                }
            }
            """;

        var references = await CompileRetiredFixtureReferencesAsync(
            NestedObsoleteHomonymAttribute,
            NestedObsoleteHomonymDeclaration);

        var registry = await GenerateRegistryAsync(source, references);

        Assert.Contains("global::Fixtures.RowsBase<global::Fixtures.Retired>.Rows", registry);

        await AssertGeneratedOutputCompilesAsync(source, extraReferences: references);
    }

    private const string ConcurrentlyGeneratedRows = """
        using System.Collections.Generic;

        namespace TestProject;

        public partial class DataTests
        {
            public static new IEnumerable<object[]> Rows => new[] { new object[] { 99 } };
        }
        """;

    private const string ConcurrentlyGeneratedValues = """
        using System.Collections.Generic;

        namespace TestProject;

        public partial class DataTests
        {
            public static new IEnumerable<int> Values => new[] { 99 };
        }
        """;

    private static async Task AssertGeneratedOutputCompilesAsync(
        string source,
        string? concurrentlyGeneratedSource = null,
        IEnumerable<MetadataReference>? extraReferences = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken,
            extraReferences);

        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out _, cancellationToken);

        if (concurrentlyGeneratedSource is not null)
        {
            updated = updated.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                concurrentlyGeneratedSource,
                path: "Concurrent.g.cs",
                cancellationToken: cancellationToken));
        }

        var errors = updated.GetDiagnostics(cancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();

        Assert.Empty(errors);
    }

    private static async Task<string> GenerateRegistryAsync(
        string source,
        IEnumerable<MetadataReference>? extraReferences = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken,
            extraReferences);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken);

        return driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();
    }

    // An image, because two cases need the same assembly under different references.
    private static async Task<ImmutableArray<byte>> CompileFixtureAssemblyAsync(string assemblyName)
    {
        const string source = """
            namespace Fixtures
            {
                public class RowsBase
                {
                    public static System.Collections.Generic.IEnumerable<object[]> Rows =>
                        new[] { new object[] { 1 } };

                    public static System.Collections.Generic.IEnumerable<int> Values =>
                        new[] { 1 };
                }
            }
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        var references = await TestReferenceAssemblies.Net10.ResolveAsync(language: null, cancellationToken);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream, cancellationToken: cancellationToken);
        Xunit.Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics));

        return ImmutableArray.Create(stream.ToArray());
    }

    private static async Task<ImmutableArray<byte>> CompileDualRowsAssemblyAsync()
    {
        const string source = """
            namespace Fixtures
            {
                public class AliasedRow
                {
                }

                public class DualRows :
                    System.Collections.Generic.IEnumerable<AliasedRow>,
                    System.Collections.Generic.IEnumerable<object[]>
                {
                    System.Collections.Generic.IEnumerator<AliasedRow>
                        System.Collections.Generic.IEnumerable<AliasedRow>.GetEnumerator() =>
                        ((System.Collections.Generic.IEnumerable<AliasedRow>)new[] { new AliasedRow() })
                            .GetEnumerator();

                    System.Collections.Generic.IEnumerator<object[]>
                        System.Collections.Generic.IEnumerable<object[]>.GetEnumerator() =>
                        ((System.Collections.Generic.IEnumerable<object[]>)new[] { new object[] { 1 } })
                            .GetEnumerator();

                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                        new[] { new object[] { 1 } }.GetEnumerator();
                }
            }
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        var references = await TestReferenceAssemblies.Net10.ResolveAsync(language: null, cancellationToken);
        var compilation = CSharpCompilation.Create(
            "AliasedDualRows",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream, cancellationToken: cancellationToken);
        Xunit.Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics));

        return ImmutableArray.Create(stream.ToArray());
    }

    private static async Task<ImmutableArray<byte>> CompileShadowingTypeAssemblyAsync()
    {
        const string source = """
            public class Fixtures
            {
                public class RowsBase
                {
                    public static System.Collections.Generic.IEnumerable<object[]> Rows =>
                        new[] { new object[] { 99 } };
                }
            }
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        var references = await TestReferenceAssemblies.Net10.ResolveAsync(language: null, cancellationToken);
        var compilation = CSharpCompilation.Create(
            "ShadowingType",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream, cancellationToken: cancellationToken);
        Xunit.Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics));

        return ImmutableArray.Create(stream.ToArray());
    }

    private const string DualRowsDeclaration = """
        public sealed class DualRows :
            System.Collections.Generic.IEnumerable<object[]>,
            System.Collections.Generic.IEnumerable<NextUnit.TestDataRow<int>>
        {
            System.Collections.Generic.IEnumerator<object[]>
                System.Collections.Generic.IEnumerable<object[]>.GetEnumerator() =>
                ((System.Collections.Generic.IEnumerable<object[]>)new[] { new object[] { 1 } })
                    .GetEnumerator();

            System.Collections.Generic.IEnumerator<NextUnit.TestDataRow<int>>
                System.Collections.Generic.IEnumerable<NextUnit.TestDataRow<int>>.GetEnumerator() =>
                ((System.Collections.Generic.IEnumerable<NextUnit.TestDataRow<int>>)
                    new[] { new NextUnit.TestDataRow<int>(2) }).GetEnumerator();

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                new[] { new object[] { 1 } }.GetEnumerator();
        }
        """;

    private const string ErrorObsoleteAttribute = """[System.Obsolete("Retired.", true)]""";

    private const string WarningObsoleteAttribute = """[System.Obsolete("Retired.")]""";

    private const string NestedObsoleteHomonymAttribute = """[System.Outer.Obsolete("Retired.", true)]""";

    private const string NestedObsoleteHomonymDeclaration = """
        namespace System
        {
            public class Outer
            {
                public class ObsoleteAttribute : System.Attribute
                {
                    public ObsoleteAttribute(string message, bool error)
                    {
                    }
                }
            }
        }
        """;

    // Compiled twice under one identity: only the first version can be used without CS0619.
    private static async Task<MetadataReference[]> CompileRetiredFixtureReferencesAsync(
        string attribute,
        string extraDeclarations = "")
    {
        const string retiredWithoutAttribute = """
            namespace Fixtures
            {
                public class Retired
                {
                }
            }
            """;

        const string closingSource = """
            namespace Fixtures
            {
                public class RowsBase<TFixture>
                {
                    public static System.Collections.Generic.IEnumerable<object[]> Rows =>
                        new[] { new object[] { 1 } };
                }

                public class ClosedRowsBase : RowsBase<Retired>
                {
                }
            }
            """;

        var retiredSource = $$"""
            {{extraDeclarations}}

            namespace Fixtures
            {
                {{attribute}}
                public class Retired
                {
                }
            }
            """;

        var bindable = Reference(await CompileAssemblyAsync("RetiredFixtures", retiredWithoutAttribute));

        return
        [
            Reference(await CompileAssemblyAsync("ClosingFixtures", closingSource, bindable)),
            Reference(await CompileAssemblyAsync("RetiredFixtures", retiredSource)),
        ];
    }

    // Compiled twice under one identity: only the first version can be used without CS0619.
    private static async Task<MetadataReference[]> CompileRetiredRowTypeReferencesAsync()
    {
        const string retiredWithoutAttribute = """
            namespace Fixtures
            {
                public class Retired
                {
                }
            }
            """;

        const string dualRowsSource = """
            namespace Fixtures
            {
                public class RetiredDualRows :
                    System.Collections.Generic.IEnumerable<Retired>,
                    System.Collections.Generic.IEnumerable<object[]>
                {
                    System.Collections.Generic.IEnumerator<Retired>
                        System.Collections.Generic.IEnumerable<Retired>.GetEnumerator() =>
                        ((System.Collections.Generic.IEnumerable<Retired>)new[] { new Retired() })
                            .GetEnumerator();

                    System.Collections.Generic.IEnumerator<object[]>
                        System.Collections.Generic.IEnumerable<object[]>.GetEnumerator() =>
                        ((System.Collections.Generic.IEnumerable<object[]>)new[] { new object[] { 1 } })
                            .GetEnumerator();

                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                        new[] { new object[] { 1 } }.GetEnumerator();
                }
            }
            """;

        var retiredSource = $$"""
            namespace Fixtures
            {
                {{ErrorObsoleteAttribute}}
                public class Retired
                {
                }
            }
            """;

        var bindable = Reference(await CompileAssemblyAsync("RetiredRowFixtures", retiredWithoutAttribute));

        return
        [
            Reference(await CompileAssemblyAsync("DualRowsFixtures", dualRowsSource, bindable)),
            Reference(await CompileAssemblyAsync("RetiredRowFixtures", retiredSource)),
        ];
    }

    private static async Task<ImmutableArray<byte>> CompileAssemblyAsync(
        string assemblyName,
        string source,
        params MetadataReference[] extraReferences)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var references = await TestReferenceAssemblies.Net10.ResolveAsync(language: null, cancellationToken);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            [.. references, .. extraReferences],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream, cancellationToken: cancellationToken);
        Xunit.Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics));

        return ImmutableArray.Create(stream.ToArray());
    }

    private static MetadataReference Reference(ImmutableArray<byte> image, params string[] aliases) =>
        MetadataReference.CreateFromImage(
            image,
            new MetadataReferenceProperties(aliases: ImmutableArray.Create(aliases)));
}
