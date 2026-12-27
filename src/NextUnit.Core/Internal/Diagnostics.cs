namespace NextUnit.Internal;

/// <summary>
/// Best-effort diagnostic output for non-fatal warnings.
/// </summary>
internal static class Diagnostics
{
    // The platform reads these properties later, outside the publisher's exception boundary.
    // Never attach a broken exception to the replacement: reporters also walk inner exceptions.
    internal static Exception ForReporting(Exception error)
    {
        if (DiagnosticPolicy.Shared)
        {
            // Reporters can inspect exceptions after publication, including inner exceptions and Data.
            return new InvalidOperationException(DiagnosticPolicy.Omitted);
        }

        try
        {
            _ = error.Message;
            _ = error.StackTrace;
            _ = error.ToString();
            return error;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            var message = Message(error);
            var name = error.GetType().FullName;
            var fallback = new InvalidOperationException(name == message ? message : $"{name}: {message}");
            try
            {
                if (error.StackTrace is { Length: > 0 } trace)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.SetRemoteStackTrace(fallback, trace);
                }
            }
            catch (Exception stackError) when (!ExceptionHelper.IsCriticalFailure(stackError))
            {
                // A broken stack accessor must not suppress the type and message.
            }
            return fallback;
        }
    }

    internal static string Message(Exception error)
    {
        try
        {
            return error.Message;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return error.GetType().FullName ?? error.GetType().Name;
        }
    }

    internal static string Describe(Exception error)
    {
        if (DiagnosticPolicy.Shared)
        {
            return DiagnosticPolicy.Omitted;
        }

        try
        {
            return error.ToString();
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return $"{error.GetType().FullName}: {Message(error)}";
        }
    }

    internal static string? StackTrace(Exception error)
    {
        if (DiagnosticPolicy.Shared)
        {
            return null;
        }

        try
        {
            return error.InnerException is not null || error is System.Reflection.ReflectionTypeLoadException
                ? Describe(error)
                : error.StackTrace;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return Message(error);
        }
    }

    /// <summary>
    /// Writes a diagnostic message to standard error, swallowing any failure of the writer itself.
    /// </summary>
    /// <remarks>
    /// The error stream can be closed or redirected to a broken pipe (ObjectDisposedException / IOException).
    /// Diagnostic output must never turn into a discovery/cleanup failure or mask the original exception,
    /// so writer failures are ignored here.
    /// </remarks>
    public static void SafeWriteError(string message) => WriteError(message, null);

    /// <summary>
    /// Writes a diagnostic prefix and an exception to standard error, stringifying the exception inside
    /// the guard so that a custom exception whose <see cref="object.ToString"/> throws cannot escape.
    /// </summary>
    public static void SafeWriteError(string prefix, Exception exception) => WriteError(prefix, exception);

    private static void WriteError(string message, Exception? exception)
    {
        try
        {
            Console.Error.WriteLine(DiagnosticPolicy.Shared
                ? "[NextUnit] " + DiagnosticPolicy.Omitted
                : exception is null ? message : $"{message}: {Describe(exception)}");
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalException(ex))
        {
            // Diagnostic output must not mask the original error.
        }
    }
}
