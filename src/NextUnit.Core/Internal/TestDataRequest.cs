namespace NextUnit.Internal;

/// <summary>
/// Binds public row metadata to the argument count of the generated invoker.
/// </summary>
internal sealed class TestDataRequest(ITestDataReference reference, int? expectedCount)
{
    internal const string SuffixStart = "[ref-";

    public ITestDataReference Reference { get; } = reference;

    public async ValueTask PrepareAsync(
        Dictionary<ITestDataReference, object?[]> loaded,
        CancellationToken token)
    {
        if (!loaded.TryGetValue(Reference, out var arguments))
        {
            var pending = Reference.LoadArgumentsAsync(token);
            arguments = pending.IsCompletedSuccessfully
                ? pending.Result
                : await WaitForLoadAsync(pending.AsTask(), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            loaded.Add(Reference, arguments);
        }

        if (expectedCount is int count && arguments.Length != count)
        {
            throw new InvalidOperationException(
                $"The referenced test data provided {arguments.Length} argument(s), but the test expects {count}.");
        }
    }

    private static async Task<object?[]> WaitForLoadAsync(Task<object?[]> task, CancellationToken token)
    {
        try
        {
            return await task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // An uncooperative loader can still fault after the run has stopped waiting for it.
            DiscoveryCancellation.Track(task, token);
            AbandonedWork.Observe(task);
            throw;
        }
    }
}
