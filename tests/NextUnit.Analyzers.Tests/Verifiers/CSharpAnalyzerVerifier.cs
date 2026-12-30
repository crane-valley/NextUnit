using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace NextUnit.Analyzers.Tests.Verifiers;

public static class CSharpAnalyzerVerifier<TAnalyzer>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    public static DiagnosticResult Diagnostic(string diagnosticId)
        => CSharpAnalyzerVerifier<TAnalyzer, DefaultVerifier>.Diagnostic(diagnosticId);

    public static DiagnosticResult Diagnostic(DiagnosticDescriptor descriptor)
        => CSharpAnalyzerVerifier<TAnalyzer, DefaultVerifier>.Diagnostic(descriptor);

    public static async Task VerifyAnalyzerAsync(string source, params DiagnosticResult[] expected)
    {
        var test = new Test
        {
            TestCode = source,
        };

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync(CancellationToken.None);
    }

    // Only a second assembly can show rules that turn on internal and private protected.
    public static async Task VerifyAnalyzerWithLibraryAsync(
        string source,
        string librarySource,
        params DiagnosticResult[] expected)
    {
        const string LibraryProject = "TestLibrary";

        var test = new Test
        {
            TestCode = source,
        };

        test.TestState.AdditionalProjects.Add(
            LibraryProject,
            new ProjectState(LibraryProject, LanguageNames.CSharp, "/Library/", "cs"));
        test.TestState.AdditionalProjects[LibraryProject].Sources.Add(("Library.cs", librarySource));
        test.TestState.AdditionalProjectReferences.Add(LibraryProject);

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync(CancellationToken.None);
    }

    // Compiles against the real NextUnit.Core, because a hand-written stub could drift from it.
    public class Test : CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
    {
        public Test()
        {
            ReferenceAssemblies = TestReferenceAssemblies.Net10;
            TestState.AdditionalReferences.Add(typeof(TestAttribute).Assembly);
        }
    }
}
