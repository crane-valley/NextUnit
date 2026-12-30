using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace NextUnit.Internal;

internal sealed class SharedInstanceStore(CancellationToken cancellationToken = default)
{
    internal static SharedInstanceStore Standalone { get; } = new();

    internal CancellationToken CancellationToken { get; } = cancellationToken;

    private const string DefaultKey = "default";

    private readonly ConcurrentDictionary<SharedInstanceKey, Lazy<SharedInstance>> _instances = new();

    private readonly Lock _gate = new();

    private readonly List<SharedInstance> _live = [];

    private long _sequence;

    public object GetOrCreate(
        Type sourceType,
        SharedType sharedType,
        string? key,
        Type testClass,
        DataSourceProviderDelegate? factory)
    {
        // A new enum member must opt into sharing, so an unknown scope counts as None.
        if (!TryCreateKey(sourceType, sharedType, key, testClass, out var instanceKey))
        {
            // Rows may borrow the source, so even an instance nobody shares lives until the session ends.
            var instance = CreateInstance(sourceType, factory);
            if (instance is IDisposable or IAsyncDisposable)
            {
                Register(instance);
            }
            return instance;
        }

        // ConcurrentDictionary may run a losing factory, and nothing would dispose the instance it dropped.
        var lazy = _instances.GetOrAdd(
            instanceKey,
            _ => new Lazy<SharedInstance>(
                () => Register(CreateInstance(sourceType, factory)),
                LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return lazy.Value.Instance;
        }
        catch
        {
            // A Lazy remembers the exception its factory threw. Evicting it lets the next expansion retry.
            _instances.TryRemove(new KeyValuePair<SharedInstanceKey, Lazy<SharedInstance>>(instanceKey, lazy));
            throw;
        }
    }

    public async ValueTask DisposeAllAsync()
    {
        List<SharedInstance> removed;

        lock (_gate)
        {
            _instances.Clear();

            removed = [.. _live];
            _live.Clear();
        }

        removed.Sort(static (left, right) => right.Sequence.CompareTo(left.Sequence));

        List<Exception>? failures = null;

        foreach (var entry in removed)
        {
            try
            {
                await DisposeHelper.PreferAsyncDisposeAsync(entry.Instance).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                (failures ??= []).Add(ex);
            }
        }

        if (failures is null)
        {
            return;
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        throw new AggregateException("One or more shared data source instances failed to dispose.", failures);
    }

    public void DisposeAll()
    {
        if (SynchronizationContext.Current is not null || TaskScheduler.Current != TaskScheduler.Default)
        {
            Task.Run(() => DisposeAllAsync().AsTask()).GetAwaiter().GetResult();
            return;
        }
        DisposeAllAsync().AsTask().GetAwaiter().GetResult();
    }

    private SharedInstance Register(object instance)
    {
        var created = new SharedInstance(instance, Interlocked.Increment(ref _sequence));

        lock (_gate)
        {
            _live.Add(created);
        }

        return created;
    }

    private static bool TryCreateKey(
        Type sourceType,
        SharedType sharedType,
        string? key,
        Type testClass,
        out SharedInstanceKey instanceKey)
    {
        switch (sharedType)
        {
            case SharedType.Keyed:
                instanceKey = new SharedInstanceKey(sharedType, sourceType, null, null, key ?? DefaultKey);
                return true;

            case SharedType.PerClass:
                instanceKey = new SharedInstanceKey(sharedType, sourceType, testClass, null, null);
                return true;

            // Keyed by the test assembly, because two of them can use one source type in the same run.
            case SharedType.PerAssembly:
                instanceKey = new SharedInstanceKey(sharedType, sourceType, null, testClass.Assembly, null);
                return true;

            case SharedType.PerSession:
                instanceKey = new SharedInstanceKey(sharedType, sourceType, null, null, null);
                return true;

            default:
                instanceKey = default;
                return false;
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2067",
        Justification = "The source generator roots class data source constructors with DynamicDependency.")]
    private static object CreateInstance(
        Type sourceType,
        DataSourceProviderDelegate? factory)
    {
        try
        {
            if (factory is not null)
            {
                return factory()
                    ?? throw new InvalidOperationException(
                        $"Failed to create instance of '{sourceType.FullName}': factory returned null");
            }

            return Activator.CreateInstance(sourceType)
                ?? throw new InvalidOperationException(
                    $"Failed to create instance of '{sourceType.FullName}': Activator returned null");
        }
        catch (TargetInvocationException ex)
        {
            throw new InvalidOperationException(
                $"Failed to create instance of '{sourceType.FullName}'",
                ex.InnerException ?? ex);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Failed to create instance of '{sourceType.FullName}'",
                ex);
        }
    }

    private readonly record struct SharedInstanceKey(
        SharedType Scope,
        Type SourceType,
        Type? TestClass,
        Assembly? TestAssembly,
        string? Key);

    private sealed class SharedInstance
    {
        public SharedInstance(object instance, long sequence)
        {
            Instance = instance;
            Sequence = sequence;
        }

        public object Instance { get; }

        public long Sequence { get; }
    }
}
