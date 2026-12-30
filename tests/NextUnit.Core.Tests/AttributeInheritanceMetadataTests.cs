using System.Reflection;

namespace NextUnit.Core.Tests;

public class AttributeInheritanceMetadataTests
{
    private static readonly HashSet<string> _inheritedAttributes = new(StringComparer.Ordinal)
    {
        "NextUnit.CategoryAttribute",
        "NextUnit.CultureAttribute",
        "NextUnit.DisplayNameFormatterAttribute",
        "NextUnit.DisplayNameFormatterAttribute`1",
        "NextUnit.ExecutionPriorityAttribute",
        "NextUnit.ExplicitAttribute",
        "NextUnit.FlakyAttribute",
        "NextUnit.InvariantCultureAttribute",
        "NextUnit.NotInParallelAttribute",
        "NextUnit.ParallelGroupAttribute",
        "NextUnit.ParallelLimitAttribute",
        "NextUnit.RetryAttribute",
        "NextUnit.RetryAttribute`1",
        "NextUnit.TagAttribute",
        "NextUnit.TimeoutAttribute",
        "NextUnit.UICultureAttribute",
    };

    [Test]
    public void EveryPublicAttribute_DeclaresTheInheritedValueTheGeneratorImplements()
    {
        var attributes = PublicAttributeTypes();

        // Without this, the check below would pass on an empty set.
        Assert.NotEmpty(attributes);

        var offenders = Names(attributes.Where(static type =>
            Usage(type)?.Inherited != _inheritedAttributes.Contains(NameOf(type))));

        Assert.Empty(
            offenders,
            $"These attributes declare an Inherited value the generator does not implement: {string.Join(", ", offenders)}");
    }

    [Test]
    public void EveryInheritedAttributeName_ResolvesToAnAttributeThatExists()
    {
        var declared = PublicAttributeTypes().Select(NameOf).ToHashSet(StringComparer.Ordinal);

        var missing = _inheritedAttributes.Where(name => !declared.Contains(name)).OrderBy(
            static name => name, StringComparer.Ordinal).ToList();

        // A dead entry in the map offends nothing, so the check below cannot see it.
        Assert.Empty(missing, $"These names are in the inherited map but declare no attribute: {string.Join(", ", missing)}");
    }

    [Test]
    public void EveryPublicAttribute_DeclaresAttributeUsage()
    {
        var attributes = PublicAttributeTypes();
        Assert.NotEmpty(attributes);

        var offenders = Names(attributes.Where(static type => Usage(type) is null));

        Assert.Empty(
            offenders,
            $"These attributes declare no [AttributeUsage]: {string.Join(", ", offenders)}");
    }

    [Test]
    public void AnInheritedAttribute_IsVisibleOnADerivedClassThroughReflection()
    {
        Assert.NotEmpty(typeof(DerivedConfiguration).GetCustomAttributes(typeof(TimeoutAttribute), inherit: true));
        Assert.Empty(typeof(DerivedConfiguration).GetCustomAttributes(typeof(TimeoutAttribute), inherit: false));
    }

    [Test]
    public void AnUninheritedAttribute_IsNotVisibleOnAnOverrideThroughReflection()
    {
        var run = typeof(DerivedConfiguration).GetMethod(nameof(BaseConfiguration.Run))!;

        Assert.NotEmpty(run.GetCustomAttributes(typeof(TimeoutAttribute), inherit: true));
        Assert.Empty(run.GetCustomAttributes(typeof(SkipAttribute), inherit: true));
    }

    [Timeout(30_000)]
    private class BaseConfiguration
    {
        [Timeout(15_000)]
        [Skip("base only")]
        public virtual void Run()
        {
        }
    }

    private sealed class DerivedConfiguration : BaseConfiguration
    {
        public override void Run()
        {
        }
    }

    private static List<Type> PublicAttributeTypes() =>
        typeof(TestAttribute).Assembly.GetExportedTypes()
            .Where(static type => !type.IsAbstract && typeof(Attribute).IsAssignableFrom(type))
            .ToList();

    private static string NameOf(Type type) => type.FullName ?? type.Name;

    private static List<string> Names(IEnumerable<Type> types) =>
        types
            .Select(NameOf)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToList();

    private static AttributeUsageAttribute? Usage(Type type) =>
        type.GetCustomAttribute<AttributeUsageAttribute>(inherit: false);
}
