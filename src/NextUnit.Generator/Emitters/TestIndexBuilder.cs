using System.Globalization;
using System.Text;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Emitters;

/// <summary>
/// Collects the base identities used by the registry. The tool reads this constant from metadata
/// without loading the test assembly. The line format is versioned by the field name.
/// </summary>
internal sealed class TestIndexBuilder
{
    private readonly StringBuilder _entries = new();

    public void Add(char kind, TestMethodDescriptor test, string baseId)
    {
        // A dynamic source can produce zero or many rows with their own flags at discovery.
        var repeat = kind == 'S' ? test.RepeatCount.GetValueOrDefault() : 0;
        _entries.Append(kind)
            .Append(test.IsExplicit ? '1' : '0')
            .Append(test.IsSkipped ? '1' : '0')
            .Append(repeat.ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(baseId).Append('\n');
    }

    public string GetDeclaration()
        => $"internal const string TestIndexV1 = {AttributeHelper.ToLiteral(_entries.ToString())};";
}
