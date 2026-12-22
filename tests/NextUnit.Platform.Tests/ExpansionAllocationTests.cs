using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class ExpansionAllocationTests
{
    [Test]
    public void Template_FormatsOnlyReferencedArgumentsOnceAndLeavesInsertedBracesAlone()
    {
        var used = new CountingArgument();
        var unused = new CountingArgument();
        var result = DisplayNameBuilder.FormatWithPlaceholders("{1}/{0}/{1}/{01}/{99}", [42, used, unused]);

        Assert.Equal("{2}/42/{2}/{01}/{99}", result);
        Assert.Equal(1, used.Calls);
        Assert.Equal(0, unused.Calls);
    }

    [Test]
    public void Template_PreservesInvalidIndicesAndHandlesMultiDigitArguments()
    {
        var values = Enumerable.Range(0, 11).Cast<object?>().ToArray();
        const string template = "{10}/{1}/{0}/{01}/{11}/{2147483648}/{}/{-1}/{ 1}/{0";
        var name = DisplayNameBuilder.FormatWithPlaceholders(template, values);
        Assert.Equal("10/1/0/{01}/{11}/{2147483648}/{}/{-1}/{ 1}/{0", name);
        const string unchanged = "plain text {001} and {99}";
        Assert.Same(unchanged, DisplayNameBuilder.FormatWithPlaceholders(unchanged, values));
    }

    [Test]
    public void CombinedRows_KeepIndependentArgumentsInProductOrder()
    {
        var descriptor = new CombinedDataSourceDescriptor
        {
            BaseId = "Suite.Add",
            MethodName = "Add",
            TestClass = typeof(ExpansionAllocationTests),
            ParameterTypes = [typeof(int), typeof(int)],
            ParameterSources =
            [
                new ParameterDataSource { ParameterIndex = 0, Kind = ParameterDataSourceKind.Inline, InlineValues = [1, 2] },
                new ParameterDataSource { ParameterIndex = 1, Kind = ParameterDataSourceKind.Inline, InlineValues = [3, 4] }
            ],
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };

        var rows = CombinedDataSourceExpander.ExpandSingle(descriptor, null).ToArray();
        Assert.Equal(4, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Equal($"Suite.Add:Combined[{i}]", rows[i].Id.Value);
            Assert.Equal(new object?[] { 1 + i / 2, 3 + i % 2 }, rows[i].Arguments);
        }
    }

    [Test]
    public void FormatterCache_ReusesLiveInstancesAndReleasesCollectibleTypes()
    {
        var formatterType = CacheCollectibleFormatter();
        for (var attempt = 0; attempt < 10 && formatterType.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(formatterType.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CacheCollectibleFormatter()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("TemporaryFormatters"), AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule("Formatters")
            .DefineType("Formatter", TypeAttributes.Public, typeof(FormatterBase)).CreateType()!;
        var formatter = DisplayNameBuilder.GetFormatter(type);
        Assert.True(ReferenceEquals(formatter, DisplayNameBuilder.GetFormatter(type)));
        return new WeakReference(type);
    }

    public class FormatterBase : IDisplayNameFormatter
    {
        public string Format(DisplayNameContext context) => "value";
    }

    private sealed class CountingArgument
    {
        public int Calls { get; private set; }

        public override string ToString()
        {
            Calls++;
            return "{2}";
        }
    }
}
