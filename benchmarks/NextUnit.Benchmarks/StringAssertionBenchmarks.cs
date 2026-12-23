using BenchmarkDotNet.Attributes;
using NextUnit.Internal;

namespace NextUnit.Benchmarks;

[MemoryDiagnoser]
public class StringAssertionBenchmarks
{
    private string? _actual;

    public enum Sample
    {
        Plain,
        Missing,
        AtLimit,
        Controls,
        Escaped,
        Unicode,
        Long,
        LongEscaped
    }

    [ParamsAllValues]
    public Sample Input { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _actual = Input switch
        {
            Sample.Plain => "abcd",
            Sample.Missing => null,
            Sample.AtLimit => new string('x', 100),
            Sample.Controls => "\u001B\t\u202E\0",
            Sample.Escaped => "a\\b\"c",
            Sample.Unicode => "注文\U0001F69A",
            Sample.Long => new string('x', 100_000),
            Sample.LongEscaped => new string('\u001B', 100_000),
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    [Benchmark]
    public string FormatMissingSubstring() =>
        AssertionMessageFormatter.FormatStringCheck(AssertionMessageFormatter.StringCheck.Substring, "xyz", _actual);

    [Benchmark]
    public string MissingSubstring()
    {
        try
        {
            Assert.Contains("xyz", _actual);
        }
        catch (AssertionFailedException error)
        {
            return error.Message;
        }
        throw new InvalidOperationException("The substring must be absent.");
    }
}
