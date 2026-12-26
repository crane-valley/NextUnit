using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

[NotInParallel]
public sealed class DiscoveryLifetimeTests
{
    [Test]
    public void DisplayNamesNeverEnumerateLazyArguments()
    {
        var calls = 0;
        IEnumerable<int> Stream()
        {
            calls++;
            yield return 17;
        }

        var stream = Stream();
        _ = DisplayNameBuilder.Build("Use", null, null, typeof(DiscoveryLifetimeTests), [stream], 0);
        _ = DisplayNameBuilder.FormatWithPlaceholders("{0}", [stream]);
        Assert.Equal(0, calls);
        Assert.Equal(17, Assert.Single(stream));
        Assert.Equal("[1, 2, 3, ...]", DisplayNameBuilder.FormatArgument(new List<int> { 1, 2, 3, 4 }));
        Assert.Equal("[3]", DisplayNameBuilder.FormatArgument(new HashSet<int> { 3 }));
        Assert.Equal("[4, 5]", DisplayNameBuilder.FormatArgument(new Queue<int>([4, 5])));
        Assert.Equal("[6, 7]", DisplayNameBuilder.FormatArgument(System.Collections.Immutable.ImmutableArray.Create(6, 7)));
    }

    [Test]
    public void SingleArgumentNamesUseTheOriginalCollectionPrefix()
    {
        var source = new List<object?>();
        source.AddRange([new MutatingItem(source), null, true, 4]);

        var name = DisplayNameBuilder.Build("Use", null, null, typeof(DiscoveryLifetimeTests), [source], 0);

        Assert.Equal("Use([first, null, true, ...])", name);
        Assert.Empty(source);
        Assert.Equal("Use(null)", DisplayNameBuilder.Build("Use", null, null, typeof(DiscoveryLifetimeTests), [null], 0));
        Assert.Equal("[]", DisplayNameBuilder.FormatArgument(Array.Empty<int>()));
        Assert.Equal("[1, 2, 3]", DisplayNameBuilder.FormatArgument(new[] { 1, 2, 3 }));
    }

    private sealed class MutatingItem(List<object?> source)
    {
        public override string ToString()
        {
            source.Clear();
            return "first";
        }
    }

    [Test]
    public async Task FormatterConstructionIsSerializedAndCanRetryAsync()
    {
        Assert.Throws<System.Reflection.TargetInvocationException>(() => DisplayNameBuilder.GetFormatter(typeof(RetryFormatter)));
        Assert.NotNull(DisplayNameBuilder.GetFormatter(typeof(RetryFormatter)));
        using var barrier = new Barrier(4);
        var calls = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return DisplayNameBuilder.GetFormatter(typeof(ConcurrentFormatter));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var values = await Task.WhenAll(calls);
        Assert.Equal(1, ConcurrentFormatter.Constructions);
        Assert.True(values.All(value => ReferenceEquals(value, values[0])));
    }

    [Test]
    public void LastRegisteredAssemblyCanUnload()
    {
        var original = GeneratedTestRegistryStore.Current!;
        try
        {
            var weak = LoadAndUnload();
            for (var attempt = 0; attempt < 10 && weak.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(weak.IsAlive);
            Assert.Null(GeneratedTestRegistryStore.Current);
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadAndUnload()
    {
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromAssemblyPath(typeof(DiscoveryLifetimeTests).Assembly.Location);
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            GC.Collect();
            Assert.Same(assembly, GeneratedTestRegistryStore.Current!.GetType().Assembly);
            return new WeakReference(context);
        }
        finally
        {
            context.Unload();
        }
    }

    private sealed class ConcurrentFormatter : IDisplayNameFormatter
    {
        public static int Constructions;

        public ConcurrentFormatter() => Interlocked.Increment(ref Constructions);
        public string Format(DisplayNameContext context) => context.MethodName;
    }

    private sealed class RetryFormatter : IDisplayNameFormatter
    {
        private static int _attempts;

        public RetryFormatter()
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new InvalidOperationException("first construction");
            }
        }

        public string Format(DisplayNameContext context) => context.MethodName;
    }
}
