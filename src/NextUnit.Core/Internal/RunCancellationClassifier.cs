namespace NextUnit.Internal;

// Adapters swallow run cancellation, so a hook's own cancellation would disappear without a wrapper.
internal static class RunCancellationClassifier
{
    public static bool IsRunCancellation(
        OperationCanceledException exception,
        CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested && exception.CancellationToken == cancellationToken;

    public static Exception ToFailure(Exception exception, string wrapMessage) =>
        exception is OperationCanceledException
            ? new InvalidOperationException(wrapMessage, exception)
            : exception;
}
