using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace NextUnit.Internal;

/// <summary>
/// The single store of shared data source instances behind <c>[ClassDataSource]</c> and
/// <c>[ValuesFrom]</c>.
/// </summary>
/// <remarks>
/// <para>
/// One store rather than one per expander: a data source type used through both attributes with the
/// same sharing scope is one instance, which is what "shared" says. Through 1.x each expander kept
/// its own four caches, so the same type reached by both attributes was instantiated twice.
/// </para>
/// <para>
/// The sharing scope is part of the key, so <see cref="SharedType.PerAssembly"/> and
/// <see cref="SharedType.PerSession"/> keep separate instances even though a single-assembly run
/// cannot tell the two lifetimes apart. They are documented as different scopes, and collapsing them
/// would change which tests share an instance rather than only which attribute they arrived through.
/// <see cref="SharedType.PerAssembly"/> also carries the test assembly, so the scope means what its
/// name says in a run that loads more than one.
/// </para>
/// <para>
/// Everything the store hands out is released by <see cref="DisposeAllAsync"/> at the end of the
/// test session, and by <see cref="DisposeAll"/> at the end of a VSTest discovery or run, which is
/// the widest boundary that adapter has. Nothing called the 1.x equivalents, so a shared instance
/// simply lived until the process exited.
/// </para>
/// </remarks>
internal sealed class SharedInstanceStore(CancellationToken cancellationToken = default)
{
    // Hosts always supply a store. Direct expander callers share the standalone scope.
    internal static SharedInstanceStore Standalone { get; } = new();

    internal CancellationToken CancellationToken { get; } = cancellationToken;

    // Null and "default" collapse onto one entry exactly as they did in 1.x. The generator requires a
    // key for SharedType.Keyed, so this only decides what a hand-built descriptor gets.
    private const string DefaultKey = "default";

    private readonly ConcurrentDictionary<SharedInstanceKey, Lazy<SharedInstance>> _instances = new();

    // Guards the boundary between registering an instance and retiring the store. Both sides are
    // short and hold no user code: a constructor runs outside it and only the finished instance is
    // published under it.
    private readonly Lock _gate = new();

    // Preserve creation order across all sharing modes for reverse disposal.
    private readonly List<SharedInstance> _live = [];

    private long _sequence;

    /// <summary>
    /// Returns the instance the given sharing scope calls for, creating it on first use.
    /// </summary>
    /// <param name="sourceType">The data source type to instantiate.</param>
    /// <param name="sharedType">The sharing scope declared on the attribute.</param>
    /// <param name="key">The key for <see cref="SharedType.Keyed"/>; ignored for other scopes.</param>
    /// <param name="testClass">The test class the data source was declared on.</param>
    /// <param name="factory">
    /// The generated factory for the type, preferred over reflection when the generator emitted one.
    /// </param>
    public object GetOrCreate(
        Type sourceType,
        SharedType sharedType,
        string? key,
        Type testClass,
        DataSourceProviderDelegate? factory)
    {
        // An unrecognized scope is treated as None rather than sharing under a key nothing else can
        // reproduce: a new enum member must opt into sharing deliberately.
        if (!TryCreateKey(sourceType, sharedType, key, testClass, out var instanceKey))
        {
            // Rows may borrow the source. Own disposable instances until the session ends
            // even when they are not reused, including when reading the first row fails.
            var instance = CreateInstance(sourceType, factory);
            if (instance is IDisposable or IAsyncDisposable)
            {
                Register(instance);
            }
            return instance;
        }

        // Lazy rather than a bare GetOrAdd factory: ConcurrentDictionary may run a losing factory and
        // throw its result away, and an instance the store never records is an instance nothing ever
        // disposes.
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
            // A Lazy remembers the exception its factory threw. Evicting the failed entry keeps the
            // 1.x behavior, where a failed creation was never cached and the next expansion retried.
            _instances.TryRemove(new KeyValuePair<SharedInstanceKey, Lazy<SharedInstance>>(instanceKey, lazy));
            throw;
        }
    }

    /// <summary>
    /// Disposes every shared instance and empties the store, in reverse creation order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reverse creation order is the same order a nest of <c>using</c> blocks would unwind in, so a
    /// data source built on top of an earlier one is released first.
    /// </para>
    /// <para>
    /// Every instance is disposed even after one of them throws, and the failures are reported
    /// together: the caller is session teardown, which has no other way to learn that a data source
    /// failed to release its resources.
    /// </para>
    /// <para>
    /// The owner must finish enumeration before retiring its store. An abandoned discovery
    /// retains its own store until its last reader exits.
    /// </para>
    /// </remarks>
    /// <exception cref="AggregateException">More than one instance failed to dispose.</exception>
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
            // IsCriticalFailure, not IsCriticalException: a disposer is free to wrap what it caught,
            // and an OutOfMemoryException arriving inside an AggregateException must still end the
            // run rather than be filed as one badly behaved data source.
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

    /// <summary>
    /// Disposes every shared instance from a caller that has no asynchronous context, blocking on
    /// asynchronous disposal.
    /// </summary>
    /// <remarks>
    /// This exists for the VSTest adapter, whose <c>ITestExecutor</c> contract is synchronous and
    /// already blocks on the run itself.
    /// </remarks>
    public void DisposeAll()
    {
        // Start user disposal away from a synchronization context the caller is about to block.
        if (SynchronizationContext.Current is not null || TaskScheduler.Current != TaskScheduler.Default)
        {
            Task.Run(() => DisposeAllAsync().AsTask()).GetAwaiter().GetResult();
            return;
        }
        DisposeAllAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Records a freshly created instance as live and stamps it with its creation order.
    /// </summary>
    private SharedInstance Register(object instance)
    {
        var created = new SharedInstance(instance, Interlocked.Increment(ref _sequence));

        lock (_gate)
        {
            _live.Add(created);
        }

        return created;
    }

    /// <summary>
    /// Builds the key an instance is shared under, or reports that the scope shares nothing.
    /// </summary>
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

            // Keyed by the assembly the tests live in, not by the data source type alone: the scope
            // says "shared across all tests in the assembly", and a data source type that two test
            // assemblies both reference would otherwise hand them one instance in a run that loads
            // both. Single-assembly runs, which is every Microsoft.Testing.Platform run, are
            // unaffected.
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

    /// <summary>
    /// Identifies one shared instance: its scope, its type, and whatever else that scope shares by.
    /// </summary>
    /// <remarks>
    /// The source type is the <see cref="Type"/> itself rather than its name, so two identically
    /// named types from different assemblies cannot collide on one instance.
    /// </remarks>
    private readonly record struct SharedInstanceKey(
        SharedType Scope,
        Type SourceType,
        Type? TestClass,
        Assembly? TestAssembly,
        string? Key);

    /// <summary>
    /// One stored instance and the position it was created at, which fixes the disposal order.
    /// </summary>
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
