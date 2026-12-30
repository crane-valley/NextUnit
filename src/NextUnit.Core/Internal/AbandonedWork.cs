namespace NextUnit.Internal;

internal static class AbandonedWork
{
    // Awaiting abandoned work would bring back the hang that cancellation ended. Reading the exception
    // keeps a later fault from surfacing as an unobserved one.
    public static void Observe(Task task) =>
        _ = task.ContinueWith(
            static failed => _ = failed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
}
