using System.Reflection;

namespace NextUnit.Internal;

internal static class ExceptionHelper
{
    // Await rethrows just one fault. A skip or retriable failure must not hide sibling faults.
    public static Task ObserveAsync(Task task) =>
        task.IsCompletedSuccessfully ? Task.CompletedTask : AwaitFaultsAsync(task);

    private static async Task AwaitFaultsAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch when (task.Exception is { InnerExceptions.Count: > 1 } failures)
        {
            if (!IsCriticalFailure(failures))
            {
                if (failures.InnerExceptions.All(static error => error is AssertionFailedException))
                {
                    throw new AssertionFailedException(failures.Message, failures);
                }
                if (failures.InnerExceptions.All(static error => error is TestSkippedException))
                {
                    throw new TestSkippedException(failures.Message, failures);
                }
            }
            throw failures;
        }
    }

    public static bool IsCriticalException(Exception ex)
    {
        return ex is OutOfMemoryException
            or StackOverflowException
            or ThreadAbortException
            or AccessViolationException;
    }

    // Cleanup aggregates what it catches, so a critical exception can hide inside another one.
    public static bool IsCriticalFailure(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        if (IsCriticalException(exception))
        {
            return true;
        }

        if (exception is not (AggregateException or ReflectionTypeLoadException) && exception.InnerException is null)
        {
            return false;
        }

        var pending = new Stack<Exception>();
        var seen = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        pending.Push(exception);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            if (!seen.Add(current))
            {
                continue;
            }

            if (IsCriticalException(current))
            {
                return true;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current is ReflectionTypeLoadException typeLoad)
            {
                // This type leaves InnerException null.
                foreach (var loaderException in typeLoad.LoaderExceptions)
                {
                    if (loaderException is not null)
                    {
                        pending.Push(loaderException);
                    }
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }

        return false;
    }
}
