using BenchmarkDotNet.Attributes;

namespace NextUnit.Benchmarks;

[MemoryDiagnoser]
public class CollectionEqualityBenchmarks
{
    private int[] _array = null!;
    private int[] _copy = null!;
    private List<int> _left = null!;
    private List<int> _right = null!;
    private List<int> _changed = null!;

    [Params(8, 100_000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _array = Enumerable.Range(0, Count).ToArray();
        _copy = _array.ToArray();
        _left = _array.ToList();
        _right = _array.ToList();
        _changed = _array.ToList();
        _changed[^1] = -1;
    }

    [Benchmark]
    public void EqualArrays() => Assert.Equal(_array, _copy);

    [Benchmark]
    public void EqualLists() => Assert.Equal(_left, _right);

    [Benchmark]
    public void EqualArrayAndList() => Assert.Equal<IEnumerable<int>>(_array, _right);

    [Benchmark]
    public string LastItemDiffers()
    {
        try
        {
            Assert.Equal(_left, _changed);
        }
        catch (AssertionFailedException error)
        {
            return error.Message;
        }
        throw new InvalidOperationException("The final elements must differ.");
    }
}
