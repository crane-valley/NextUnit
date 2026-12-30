using NextUnit.Analyzers.Analyzers;
using NextUnit.Analyzers.Tests.Verifiers;
using Xunit;

namespace NextUnit.Analyzers.Tests;

public class ParallelLimitValueAnalyzerTests
{
    [Fact]
    public async Task ZeroOnAMethod_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    [Test]
    [ParallelLimit(0)]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(7, 20, 7, 21)
            .WithArguments(0);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ZeroOnAClass_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

[ParallelLimit(0)]
public class Tests
{
    [Test]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(4, 16, 4, 17)
            .WithArguments(0);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ZeroOnTheAssembly_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

[assembly: ParallelLimit(0)]

public class Tests
{
    [Test]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(4, 26, 4, 27)
            .WithArguments(0);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task BelowMinusOne_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

[assembly: ParallelLimit(-2)]

public class Tests
{
    [Test]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(4, 26, 4, 28)
            .WithArguments(-2);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task MinusOne_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

[assembly: ParallelLimit(-1)]

public class Tests
{
    [Test]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(4, 26, 4, 28)
            .WithArguments(-1);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ZeroWrittenAsAnotherIntegralType_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;

public class Tests
{
    [Test]
    [ParallelLimit((short)0)]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(7, 20, 7, 28)
            .WithArguments(0);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task PositiveValues_ReportNoDiagnosticAsync()
    {
        var source = @"
using NextUnit;

[assembly: ParallelLimit(8)]

[ParallelLimit(4)]
public class Tests
{
    [Test]
    [ParallelLimit(1)]
    public void TestMethod()
    {
    }
}";

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task AliasedAttribute_ReportsDiagnosticAsync()
    {
        var source = @"
using NextUnit;
using Throttle = NextUnit.ParallelLimitAttribute;

public class Tests
{
    [Test]
    [Throttle(0)]
    public void TestMethod()
    {
    }
}";

        var expected = CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>
            .Diagnostic("NU0019")
            .WithSpan(8, 15, 8, 16)
            .WithArguments(0);

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task ForeignAttribute_ReportsNoDiagnosticAsync()
    {
        var source = @"
namespace Other
{
    public sealed class ParallelLimitAttribute : System.Attribute
    {
        public ParallelLimitAttribute(int maxDegreeOfParallelism) { }
    }
}

namespace Consumer
{
    using Other;

    [ParallelLimit(0)]
    public class Tests
    {
        public void TestMethod()
        {
        }
    }
}";

        await CSharpAnalyzerVerifier<ParallelLimitValueAnalyzer>.VerifyAnalyzerAsync(source);
    }
}
