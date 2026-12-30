namespace NextUnit.Internal;

internal static class Diagnostics
{
    // The platform reads these properties later, outside the publisher's exception boundary, and reporters
    // walk inner exceptions, so a broken exception must never be attached.
    internal static Exception ForReporting(Exception error)
    {
        if (DiagnosticPolicy.Shared)
        {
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

    public static void SafeWriteError(string message) => WriteError(message, null);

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
