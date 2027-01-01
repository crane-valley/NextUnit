using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

internal static class NextUnitAttributeNames
{
    public const string GlobalPrefix = "global::";

    public const string Namespace = "NextUnit";

    public static bool MatchesNonGeneric(AttributeData attribute, string simpleName) =>
        attribute.AttributeClass is
        {
            Arity: 0,
            ContainingType: null,
            ContainingNamespace: { Name: Namespace, ContainingNamespace.IsGlobalNamespace: true }
        } type && type.Name == simpleName;

    public const string Test = "NextUnit.TestAttribute";
    public const string Before = "NextUnit.BeforeAttribute";
    public const string After = "NextUnit.AfterAttribute";
    public const string NotInParallel = "NextUnit.NotInParallelAttribute";
    public const string ParallelGroup = "NextUnit.ParallelGroupAttribute";
    public const string ParallelLimit = "NextUnit.ParallelLimitAttribute";
    public const string DependsOn = "NextUnit.DependsOnAttribute";
    public const string Skip = "NextUnit.SkipAttribute";
    public const string Explicit = "NextUnit.ExplicitAttribute";
    public const string TestData = "NextUnit.TestDataAttribute";
    public const string Category = "NextUnit.CategoryAttribute";
    public const string Tag = "NextUnit.TagAttribute";
    public const string Timeout = "NextUnit.TimeoutAttribute";
    public const string Retry = "NextUnit.RetryAttribute";
    public const string Culture = "NextUnit.CultureAttribute";
    public const string UICulture = "NextUnit.UICultureAttribute";
    public const string InvariantCulture = "NextUnit.InvariantCultureAttribute";
    public const string Flaky = "NextUnit.FlakyAttribute";
    public const string Repeat = "NextUnit.RepeatAttribute";
    public const string DisplayName = "NextUnit.DisplayNameAttribute";
    public const string DisplayNameFormatter = "NextUnit.DisplayNameFormatterAttribute";
    public const string Matrix = "NextUnit.MatrixAttribute";
    public const string MatrixExclusion = "NextUnit.MatrixExclusionAttribute";
    public const string Values = "NextUnit.ValuesAttribute";
    public const string ValuesFromMember = "NextUnit.ValuesFromMemberAttribute";
    public const string ExecutionPriority = "NextUnit.ExecutionPriorityAttribute";
    public const string ITestOutput = "NextUnit.Core.ITestOutput";
    public const string ITestContext = "NextUnit.Core.ITestContext";

    public static readonly ImmutableHashSet<string> TestAndLifecycle =
        ImmutableHashSet.Create(Test, Before, After);

    public static class SimpleNames
    {
        public const string Test = "TestAttribute";
        public const string Arguments = "ArgumentsAttribute";
        public const string KeyedData = "KeyedDataAttribute";
        public const string Repeat = "RepeatAttribute";
        public const string Timeout = "TimeoutAttribute";

        public const string Retry = "RetryAttribute";
        public const string SkipCondition = "SkipConditionAttribute";

        public const string Culture = "CultureAttribute";
        public const string UICulture = "UICultureAttribute";
        public const string TestData = "TestDataAttribute";
        public const string ClassDataSource = "ClassDataSourceAttribute";
        public const string Matrix = "MatrixAttribute";
        public const string Values = "ValuesAttribute";
        public const string ValuesFromMember = "ValuesFromMemberAttribute";
        public const string ValuesFrom = "ValuesFromAttribute";
    }

    public static class MetadataNames
    {
        public const string TestDataRow = "TestDataRow`1";
        public const string TestDataReference = "TestDataReference`1";
    }
}
