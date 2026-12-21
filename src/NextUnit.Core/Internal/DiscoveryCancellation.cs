namespace NextUnit.Internal;

/// <summary>
/// Keeps the discovery token valid for providers that outlive the cancelled request.
/// </summary>
internal sealed class DiscoveryCancellation : IDisposable
{
    // Generated delegates pass only a token. Scope ownership to the build that invoked
    // them and require a matching token so a nested expansion cannot borrow another run.
    private static readonly AsyncLocal<DiscoveryCancellation?> _current = new();
    private readonly CancellationTokenSource _source = new();
    private int _references = 1;

    public DiscoveryCancellation() => Token = _source.Token;

    public CancellationToken Token { get; }

    public Task CancelAsync() => _source.CancelAsync();

    public async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        _current.Value = this;
        return await operation().ConfigureAwait(false);
    }

    public static void Track(Task task, CancellationToken token)
    {
        if (task.IsCompleted || _current.Value is not { } owner || owner.Token != token)
        {
            return;
        }

        Interlocked.Increment(ref owner._references);
        _ = task.ContinueWith(static (completed, state) =>
        {
            _ = completed.Exception;
            ((DiscoveryCancellation)state!).Release();
        }, owner, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public void Dispose() => Release();

    private void Release()
    {
        if (Interlocked.Decrement(ref _references) == 0)
        {
            _source.Dispose();
        }
    }
}
