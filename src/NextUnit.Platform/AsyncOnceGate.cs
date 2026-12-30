namespace NextUnit.Platform;

internal sealed class AsyncOnceGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _completed;

    public bool HasCompleted => Volatile.Read(ref _completed);

    public async Task RunOnceAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The volatile read pairs with the write below, so a caller that sees the flag sees the operation's effects.
        if (Volatile.Read(ref _completed))
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_completed)
            {
                return;
            }

            await operation(cancellationToken).ConfigureAwait(false);

            // Published only after success: a throw leaves the gate open, so the next caller retries.
            Volatile.Write(ref _completed, true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
