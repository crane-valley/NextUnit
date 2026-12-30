using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

// The registry store is process-wide, so tests that fill or empty it must not run in parallel.
public sealed class SharedInstanceStoreTests
{
    private static readonly List<string> _log = [];

    [Fact]
    public void SharedInstance_PerSessionThroughBothAttributes_IsCreatedOnce()
    {
        ExpandClassDataSource(typeof(RecordingSource<CrossAttributeScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandValuesFrom(typeof(RecordingSource<CrossAttributeScope>), SharedType.PerSession, typeof(FirstTestClass));

        Assert.Equal(1, CreatedCount<CrossAttributeScope>());
    }

    [Fact]
    public void SharedInstance_PerSessionThroughOneAttribute_IsCreatedOnce()
    {
        ExpandClassDataSource(typeof(RecordingSource<WithinAttributeScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(RecordingSource<WithinAttributeScope>), SharedType.PerSession, typeof(SecondTestClass));

        Assert.Equal(1, CreatedCount<WithinAttributeScope>());
    }

    [Fact]
    public void SharedInstance_PerClass_IsCreatedOncePerTestClass()
    {
        ExpandClassDataSource(typeof(RecordingSource<PerClassScope>), SharedType.PerClass, typeof(FirstTestClass));
        ExpandValuesFrom(typeof(RecordingSource<PerClassScope>), SharedType.PerClass, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(RecordingSource<PerClassScope>), SharedType.PerClass, typeof(SecondTestClass));

        Assert.Equal(2, CreatedCount<PerClassScope>());
    }

    [Fact]
    public void SharedInstance_Keyed_IsCreatedOncePerKey()
    {
        ExpandClassDataSource(typeof(RecordingSource<KeyedScope>), SharedType.Keyed, typeof(FirstTestClass), key: "left");
        ExpandValuesFrom(typeof(RecordingSource<KeyedScope>), SharedType.Keyed, typeof(SecondTestClass), key: "left");
        ExpandClassDataSource(typeof(RecordingSource<KeyedScope>), SharedType.Keyed, typeof(FirstTestClass), key: "right");

        Assert.Equal(2, CreatedCount<KeyedScope>());
    }

    [Fact]
    public void SharedInstance_None_IsCreatedForEveryExpansion()
    {
        ExpandClassDataSource(typeof(RecordingSource<UnsharedScope>), SharedType.None, typeof(FirstTestClass));
        ExpandValuesFrom(typeof(RecordingSource<UnsharedScope>), SharedType.None, typeof(FirstTestClass));

        Assert.Equal(2, CreatedCount<UnsharedScope>());
    }

    [Fact]
    public void SharedInstance_PerAssemblyAndPerSession_StayDistinct()
    {
        ExpandClassDataSource(typeof(RecordingSource<ScopeSeparationScope>), SharedType.PerAssembly, typeof(FirstTestClass));
        ExpandValuesFrom(typeof(RecordingSource<ScopeSeparationScope>), SharedType.PerSession, typeof(FirstTestClass));

        Assert.Equal(2, CreatedCount<ScopeSeparationScope>());
    }

    [Fact]
    public void SharedInstance_PerAssembly_IsCreatedOncePerTestAssembly()
    {
        ExpandClassDataSource(typeof(RecordingSource<AssemblyScope>), SharedType.PerAssembly, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(RecordingSource<AssemblyScope>), SharedType.PerAssembly, typeof(SecondTestClass));
        ExpandClassDataSource(typeof(RecordingSource<AssemblyScope>), SharedType.PerAssembly, typeof(Assert));

        Assert.Equal(2, CreatedCount<AssemblyScope>());
    }

    [Fact]
    public void SharedInstance_PerSession_SpansTestAssemblies()
    {
        ExpandClassDataSource(typeof(RecordingSource<SessionScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(RecordingSource<SessionScope>), SharedType.PerSession, typeof(Assert));

        Assert.Equal(1, CreatedCount<SessionScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_DisposesEveryInstanceAndEmptiesTheStoreAsync()
    {
        ExpandClassDataSource(typeof(RecordingSource<DisposalScope>), SharedType.PerSession, typeof(FirstTestClass));

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed" }, Entries<DisposalScope>());

        ExpandClassDataSource(typeof(RecordingSource<DisposalScope>), SharedType.PerSession, typeof(FirstTestClass));

        Assert.Equal(2, CreatedCount<DisposalScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_StillOwnsAnInstanceReadThroughARowReaderAsync()
    {
        ExpandClassDataSource(
            typeof(DualArmRecordingSource<ReaderDisposalScope>),
            SharedType.PerSession,
            typeof(FirstTestClass),
            rowReaders: [static source => DataSourceAdapter.FromEnumerable<object?[]>((IEnumerable<object?[]>)source)]);

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed" }, Entries<ReaderDisposalScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_ReleasesAnUnsharedInstanceAsync()
    {
        ExpandClassDataSource(typeof(RecordingSource<UnsharedDisposalScope>), SharedType.None, typeof(FirstTestClass));

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed" }, Entries<UnsharedDisposalScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_PrefersAsynchronousDisposalAsync()
    {
        ExpandClassDataSource(typeof(DualDisposableSource<DualDisposalScope>), SharedType.PerSession, typeof(FirstTestClass));

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed-async" }, Entries<DualDisposalScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_DisposesAnAsynchronousOnlyInstanceAsync()
    {
        ExpandValuesFrom(typeof(AsyncDisposableSource<AsyncDisposalScope>), SharedType.PerSession, typeof(FirstTestClass));

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed-async" }, Entries<AsyncDisposalScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_DisposesInReverseCreationOrderAsync()
    {
        ExpandClassDataSource(typeof(RecordingSource<FirstCreatedScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(RecordingSource<SecondCreatedScope>), SharedType.PerSession, typeof(FirstTestClass));

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(
            new[] { $"{nameof(SecondCreatedScope)}:disposed", $"{nameof(FirstCreatedScope)}:disposed" },
            DisposalOrder(nameof(FirstCreatedScope), nameof(SecondCreatedScope)));
    }

    [Fact]
    public async Task DisposeAllAsync_ReportsAFailureAndStillDisposesTheRestAsync()
    {
        ExpandClassDataSource(typeof(RecordingSource<SurvivingScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(FailingDisposableSource<FailingScope>), SharedType.PerSession, typeof(FirstTestClass));

        // Reverse creation order disposes the failing instance first.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SharedInstanceStore.Standalone.DisposeAllAsync().AsTask());

        Assert.Equal("dispose boom", exception.Message);
        Assert.Equal(new[] { "created", "disposed" }, Entries<SurvivingScope>());
    }

    [Fact]
    public void CriticalFailure_IsFoundThroughEveryWrapperADisposerCanUse()
    {
        Assert.True(ExceptionHelper.IsCriticalFailure(new OutOfMemoryException()));
        Assert.True(ExceptionHelper.IsCriticalFailure(new AggregateException(new OutOfMemoryException())));
        Assert.True(ExceptionHelper.IsCriticalFailure(
            new AggregateException(new AggregateException(new AccessViolationException()))));
        Assert.True(ExceptionHelper.IsCriticalFailure(
            new InvalidOperationException("wrapped", new OutOfMemoryException())));
        Assert.True(ExceptionHelper.IsCriticalFailure(
            new AggregateException(new InvalidOperationException("first"), new OutOfMemoryException())));

        // InnerException stays null here, so only LoaderExceptions shows the failure.
        var loaderFailure = new ReflectionTypeLoadException(
            [null],
            [new OutOfMemoryException()]);

        Assert.Null(loaderFailure.InnerException);
        Assert.True(ExceptionHelper.IsCriticalFailure(loaderFailure));
        Assert.True(ExceptionHelper.IsCriticalFailure(new AggregateException(loaderFailure)));
        Assert.False(ExceptionHelper.IsCriticalFailure(
            new ReflectionTypeLoadException([null], [new InvalidOperationException("ordinary")])));

        Assert.False(ExceptionHelper.IsCriticalFailure(null));
        Assert.False(ExceptionHelper.IsCriticalFailure(new InvalidOperationException("ordinary")));
        Assert.False(ExceptionHelper.IsCriticalFailure(
            new AggregateException(new InvalidOperationException("first"), new InvalidOperationException("second"))));

        Exception deeplyWrapped = new OutOfMemoryException();
        for (var depth = 0; depth < 64; depth++)
        {
            deeplyWrapped = new InvalidOperationException($"layer {depth}", deeplyWrapped);
        }

        Assert.True(ExceptionHelper.IsCriticalFailure(deeplyWrapped));
    }

    [Fact]
    public async Task DisposeAllAsync_LetsACriticalFailureInsideAnAggregateEscapeAsync()
    {
        // Reverse creation order disposes the critical one first.
        ExpandClassDataSource(typeof(RecordingSource<UntouchedScope>), SharedType.PerSession, typeof(FirstTestClass));
        ExpandClassDataSource(typeof(CriticallyFailingSource<CriticalScope>), SharedType.PerSession, typeof(FirstTestClass));

        var exception = await Assert.ThrowsAsync<AggregateException>(
            () => SharedInstanceStore.Standalone.DisposeAllAsync().AsTask());

        Assert.True(exception.Message.StartsWith("cleanup failed", StringComparison.Ordinal));
        Assert.True(exception.InnerExceptions.Any(inner => inner is OutOfMemoryException));
        Assert.Equal(new[] { "created" }, Entries<UntouchedScope>());
    }

    [Fact]
    public async Task DisposeAllAsync_StillOwnsAnInstanceCreatedWhileItWasRunningAsync()
    {
        // The constructor empties the store during its own creation, the worst interleaving that can happen.
        ExpandClassDataSource(typeof(SelfDisposingStoreSource<RacingScope>), SharedType.PerSession, typeof(FirstTestClass));

        Assert.Equal(new[] { "created" }, Entries<RacingScope>());

        await SharedInstanceStore.Standalone.DisposeAllAsync();

        Assert.Equal(new[] { "created", "disposed" }, Entries<RacingScope>());
    }

    private static void ExpandClassDataSource(
        Type sourceType,
        SharedType shared,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)] Type testClass,
        string? key = null,
        DataSourceRowReaderDelegate?[]? rowReaders = null)
    {
        var descriptor = new ClassDataSourceDescriptor
        {
            BaseId = $"Tests.{sourceType.Name}.Class",
            TestClass = testClass,
            MethodName = nameof(FirstTestClass.Run),
            DataSourceTypes = [sourceType],
            ParameterTypes = [typeof(int)],
            SharedType = shared,
            SharedKey = key,
            DataSourceRowReaders = rowReaders ?? []
        };

        Assert.NotEmpty(ClassDataSourceExpander.ExpandSingle(descriptor).ToList());
    }

    private static void ExpandValuesFrom(
        Type sourceType,
        SharedType shared,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type testClass,
        string? key = null)
    {
        var descriptor = new CombinedDataSourceDescriptor
        {
            BaseId = $"Tests.{sourceType.Name}.Combined",
            TestClass = testClass,
            MethodName = nameof(FirstTestClass.Run),
            ParameterTypes = [typeof(int)],
            ParameterSources =
            [
                new ParameterDataSource
                {
                    ParameterIndex = 0,
                    ParameterName = "value",
                    Kind = ParameterDataSourceKind.Class,
                    ClassDataSourceType = sourceType,
                    SharedType = shared,
                    SharedKey = key
                }
            ]
        };

        Assert.NotEmpty(CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());
    }

    private static void Record(Type scope, string entry)
    {
        lock (_log)
        {
            _log.Add($"{scope.Name}:{entry}");
        }
    }

    private static string[] Entries<TScope>()
    {
        var prefix = $"{typeof(TScope).Name}:";

        lock (_log)
        {
            return _log
                .Where(entry => entry.StartsWith(prefix, StringComparison.Ordinal))
                .Select(entry => entry.Substring(prefix.Length))
                .ToArray();
        }
    }

    private static int CreatedCount<TScope>() =>
        Entries<TScope>().Count(entry => entry == "created");

    private static string[] DisposalOrder(params string[] scopeNames)
    {
        lock (_log)
        {
            return _log
                .Where(entry => entry.EndsWith(":disposed", StringComparison.Ordinal)
                    && scopeNames.Contains(entry.Split(':')[0], StringComparer.Ordinal))
                .ToArray();
        }
    }

    private sealed class CrossAttributeScope;

    private sealed class WithinAttributeScope;

    private sealed class PerClassScope;

    private sealed class KeyedScope;

    private sealed class UnsharedScope;

    private sealed class ScopeSeparationScope;

    private sealed class DisposalScope;

    private sealed class ReaderDisposalScope;

    private sealed class UnsharedDisposalScope;

    private sealed class DualDisposalScope;

    private sealed class AsyncDisposalScope;

    private sealed class FirstCreatedScope;

    private sealed class SecondCreatedScope;

    private sealed class SurvivingScope;

    private sealed class FailingScope;

    private sealed class RacingScope;

    private sealed class AssemblyScope;

    private sealed class SessionScope;

    private sealed class CriticalScope;

    private sealed class UntouchedScope;

    private sealed class FirstTestClass
    {
        public void Run(int value) => _ = value;
    }

    private sealed class SecondTestClass
    {
        public void Run(int value) => _ = value;
    }

    private abstract class SingleRowSource : IEnumerable<object?[]>
    {
        public IEnumerator<object?[]> GetEnumerator()
        {
            yield return [1];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class RecordingSource<TScope> : SingleRowSource, IDisposable
    {
        public RecordingSource() => Record(typeof(TScope), "created");

        public void Dispose() => Record(typeof(TScope), "disposed");
    }

    private sealed class DualArmRecordingSource<TScope> : SingleRowSource, IEnumerable<int>, IDisposable
    {
        public DualArmRecordingSource() => Record(typeof(TScope), "created");

        public void Dispose() => Record(typeof(TScope), "disposed");

        IEnumerator<int> IEnumerable<int>.GetEnumerator() => Values().GetEnumerator();

        private static IEnumerable<int> Values()
        {
            yield return 1;
        }
    }

    private sealed class AsyncDisposableSource<TScope> : SingleRowSource, IAsyncDisposable
    {
        public AsyncDisposableSource() => Record(typeof(TScope), "created");

        public ValueTask DisposeAsync()
        {
            Record(typeof(TScope), "disposed-async");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class DualDisposableSource<TScope> : SingleRowSource, IDisposable, IAsyncDisposable
    {
        public DualDisposableSource() => Record(typeof(TScope), "created");

        public void Dispose() => Record(typeof(TScope), "disposed");

        public ValueTask DisposeAsync()
        {
            Record(typeof(TScope), "disposed-async");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailingDisposableSource<TScope> : SingleRowSource, IDisposable
    {
        public FailingDisposableSource() => Record(typeof(TScope), "created");

        public void Dispose()
        {
            Record(typeof(TScope), "disposed");
            throw new InvalidOperationException("dispose boom");
        }
    }

    private sealed class CriticallyFailingSource<TScope> : SingleRowSource, IDisposable
    {
        public CriticallyFailingSource() => Record(typeof(TScope), "created");

        public void Dispose() =>
            throw new AggregateException("cleanup failed", new OutOfMemoryException());
    }

    private sealed class SelfDisposingStoreSource<TScope> : SingleRowSource, IDisposable
    {
        public SelfDisposingStoreSource()
        {
            SharedInstanceStore.Standalone.DisposeAll();
            Record(typeof(TScope), "created");
        }

        public void Dispose() => Record(typeof(TScope), "disposed");
    }
}
