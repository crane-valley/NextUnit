using System.Diagnostics;

namespace NextUnit.Internal;

internal static class DisposeHelper
{
    public static async ValueTask DisposeAsync(object? instance)
    {
        if (instance is null)
        {
            return;
        }

        if (instance is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (instance is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    // DisposeAsync prefers IDisposable to keep how test classes were always disposed. Shared sources have no such history.
    public static async ValueTask PreferAsyncDisposeAsync(object? instance)
    {
        if (instance is null)
        {
            return;
        }

        if (instance is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (instance is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    public static void Dispose(object? instance)
    {
        if (instance is null)
        {
            return;
        }

        if (instance is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (instance is IAsyncDisposable asyncDisposable)
        {
            asyncDisposable.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
        }
    }

    public static void DisposeAllIn(IEnumerable<object> instances)
    {
        foreach (var instance in instances)
        {
            DisposeIfNeeded(instance);
        }
    }

    public static void DisposeIfNeeded(object? instance)
    {
        if (instance is null)
        {
            return;
        }

        try
        {
            if (instance is IDisposable disposable)
            {
                disposable.Dispose();
            }
            else if (instance is IAsyncDisposable asyncDisposable)
            {
                asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        catch (OutOfMemoryException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not StackOverflowException)
        {
            Debug.WriteLine($"[NextUnit] Failed to dispose shared instance '{instance.GetType().FullName}': {ex}");
        }
    }
}
