using System.Globalization;
using NextUnit.Generator.Builders;

namespace NextUnit.Generator.Emitters;

/// <summary>
/// Bounds the number of initializers in a generated method. A compact repeat has one
/// initializer but occupies its full range in the registry's single backing array.
/// </summary>
internal sealed class StaticCaseLayout(CodeWriter writer, long count, bool compact)
{
    internal const string Item = "global::NextUnit.Internal.TestCaseDescriptor";
    private const int ChunkSize = 128;
    private readonly Dictionary<string, string>? _factories = count > ChunkSize ? new(StringComparer.Ordinal) : null;
    private List<string>? _factoryFields;
    private long _offset;
    private int _initializers;
    private int _chunks;

    public bool Compact { get; } = compact;
    public bool Split => _factories is not null;

    public string? BeginInitializer(int width)
    {
        if (!Compact && !Split)
        {
            return null;
        }

        if (Split && _initializers++ % ChunkSize == 0)
        {
            if (_chunks != 0)
            {
                EndChunk();
            }

            var number = (_chunks++).ToString(CultureInfo.InvariantCulture);
            writer.WriteLine($"private static void Fill{number}({Item}[] cases)");
            writer.WriteLine("{");
            writer.Indent();
        }

        var index = _offset.ToString(CultureInfo.InvariantCulture);
        _offset += width;
        return width == 1 ? $"cases[{index}] = " : $"cases[{index} + repeat] = ";
    }

    public long FinishChunks()
    {
        if (_chunks != 0)
        {
            EndChunk();
        }

        return _offset;
    }

    private void EndChunk()
    {
        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();
    }

    public void EmitCalls()
    {
        for (var i = 0; i < _chunks; i++)
        {
            writer.WriteLine($"Fill{i.ToString(CultureInfo.InvariantCulture)}(cases);");
        }
    }

    public string Factory(string expression)
    {
        if (_factories is null)
        {
            return expression;
        }

        // The full expression includes the constructor, injected arguments and whether
        // instance hooks need a target for a static test. Only the delegate is shared.
        if (!_factories.TryGetValue(expression, out var reference))
        {
            var name = "F" + _factories.Count.ToString(CultureInfo.InvariantCulture);
            reference = "Factories." + name;
            _factories.Add(expression, reference);
            (_factoryFields ??= []).Add(
                $"internal static readonly global::NextUnit.Internal.TestClassFactoryDelegate {name} = {expression};");
        }

        return reference;
    }

    public void EmitFactories()
    {
        if (_factoryFields is null)
        {
            return;
        }

        // A nested type makes initialization independent of field order in the registry.
        writer.WriteLine("private static class Factories");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in _factoryFields)
        {
            writer.WriteLine(field);
        }

        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();
    }
}
