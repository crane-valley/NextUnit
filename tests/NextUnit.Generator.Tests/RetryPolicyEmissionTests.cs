using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

/// <summary>
/// Pins how <c>[Retry&lt;TPolicy&gt;]</c> reaches the generated registry.
/// </summary>
/// <remarks>
/// Asserted line by line rather than with a full snapshot baseline because the emission is one
/// conditional property. The existing snapshots already cover the rest of the descriptor, and their
/// staying byte-identical is itself the proof that a test without a policy emits nothing new.
/// </remarks>
public class RetryPolicyEmissionTests
{
    private const string PolicySource = """
        using System.Threading.Tasks;
        using NextUnit;

        namespace TestProject;

        public sealed class RetryOnTimeout : IRetryPolicy
        {
            public ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
                ValueTask.FromResult(context.Exception is System.TimeoutException);
        }
        """;

    [Fact]
    public async Task PolicyRetry_EmitsADirectConstructorCallAsync()
    {
        var registry = await GenerateRegistryAsync(PolicySource + """


            namespace TestProject;

            public class RetryTests
            {
                [Test]
                [Retry<RetryOnTimeout>(3, 25)]
                public void Flaky()
                {
                }
            }
            """);

        // A direct `new` keeps the policy off every reflection path and lets the trimmer see it, so
        // the emitted text - not just the behavior - is what this pins.
        Assert.Contains("0 => static () => new global::TestProject.RetryOnTimeout(),", registry);
        var retry = GeneratorDriverHarness.ReadPlan(registry).Single().Retry;
        Assert.NotNull(retry.PolicyFactory);
        Assert.Equal(3, retry.Count);
        Assert.Equal(25, retry.DelayMs);
    }

    [Fact]
    public async Task PlainRetry_EmitsNoPolicyFactoryAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;

            namespace TestProject;

            public class RetryTests
            {
                [Test]
                [Retry(3)]
                public void Flaky()
                {
                }
            }
            """);

        // The compatibility default costs nothing in the generated file.
        Assert.False(
            registry.Contains("GetRetryPolicyFactory", StringComparison.Ordinal),
            "A retry without a policy must not emit a policy factory.");
        var retry = GeneratorDriverHarness.ReadPlan(registry).Single().Retry;
        Assert.Equal(3, retry.Count);
        Assert.Null(retry.PolicyFactory);
    }

    /// <summary>
    /// A nullable-annotated type argument is only a nullability warning at the attribute, so the
    /// emitted constructor call has to drop the annotation: <c>new global::Policy?()</c> is not valid
    /// C# and would break a consumer that does not promote warnings to errors.
    /// </summary>
    [Fact]
    public async Task NullableAnnotatedPolicy_EmitsAnUnannotatedConstructorCallAsync()
    {
        var registry = await GenerateRegistryAsync(PolicySource + """


            namespace TestProject;

            #pragma warning disable CS8714
            public class RetryTests
            {
                [Test]
                [Retry<RetryOnTimeout?>(3)]
                public void Flaky()
                {
                }
            }
            #pragma warning restore CS8714
            """);

        Assert.Contains("0 => static () => new global::TestProject.RetryOnTimeout(),", registry);
    }

    /// <summary>
    /// The emitted text is parsed as C#, so an identifier that is a keyword has to keep its escape.
    /// </summary>
    [Fact]
    public async Task KeywordNamedPolicy_EmitsAnEscapedConstructorCallAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using System.Threading.Tasks;
            using NextUnit;

            namespace TestProject;

            public sealed class @event : IRetryPolicy
            {
                public ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
                    ValueTask.FromResult(true);
            }

            public class RetryTests
            {
                [Test]
                [Retry<@event>(2)]
                public void Flaky()
                {
                }
            }
            """);

        Assert.Contains("0 => static () => new global::TestProject.@event(),", registry);
    }

    [Fact]
    public async Task ClassLevelPolicyRetry_AppliesToEveryTestInTheClassAsync()
    {
        var registry = await GenerateRegistryAsync(PolicySource + """


            namespace TestProject;

            [Retry<RetryOnTimeout>(2)]
            public class RetryTests
            {
                [Test]
                public void First()
                {
                }

                [Test]
                public void Second()
                {
                }
            }
            """);

        Assert.Contains("0 => static () => new global::TestProject.RetryOnTimeout(),", registry);
        Assert.Contains("1 => static () => new global::TestProject.RetryOnTimeout(),", registry);
        var cases = GeneratorDriverHarness.ReadPlan(registry);
        Assert.Equal(2, cases.Count(static test => test.Retry is { Count: 2, PolicyFactory: not null }));
    }

    /// <summary>
    /// A method that restates the budget takes the whole declaration, policy included - which here
    /// means no policy at all.
    /// </summary>
    [Fact]
    public async Task MethodRetry_OverridesTheClassPolicyEntirelyAsync()
    {
        var registry = await GenerateRegistryAsync(PolicySource + """


            namespace TestProject;

            [Retry<RetryOnTimeout>(2)]
            public class RetryTests
            {
                [Test]
                [Retry(5)]
                public void Overriding()
                {
                }
            }
            """);

        var retry = GeneratorDriverHarness.ReadPlan(registry).Single().Retry;
        Assert.Equal(5, retry.Count);
        Assert.Null(retry.PolicyFactory);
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
}
