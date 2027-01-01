namespace NextUnit;

public static partial class Assert
{
    /// <summary>
    /// Verifies that an action throws <typeparamref name="TException"/> or a derived type.
    /// Use <see cref="ThrowsExactly{TException}(Action, string)"/> to require an exact match.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The exception that was thrown.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="action"/> is null.</exception>
    /// <exception cref="AssertionFailedException">Thrown when no exception is thrown or a different exception type is thrown.</exception>
    public static TException Throws<TException>(Action action, string? message = null)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new AssertionFailedException(
                message ?? $"Expected {typeof(TException).Name} but got {ex.GetType().Name}.",
                ex);
        }

        throw new AssertionFailedException(
            message ?? $"Expected {typeof(TException).Name} but no exception was thrown.");
    }

    /// <summary>
    /// Verifies that an asynchronous action throws <typeparamref name="TException"/> or a derived type.
    /// Use <see cref="ThrowsExactlyAsync{TException}(Func{Task}, string)"/> to require an exact match.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="action">The asynchronous action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the exception that was thrown.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="action"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="action"/> returns a null task.</exception>
    /// <exception cref="AssertionFailedException">Thrown when no exception is thrown or a different exception type is thrown.</exception>
    public static async Task<TException> ThrowsAsync<TException>(
        Func<Task> action,
        string? message = null)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(action);

        Task? task = null;
        try
        {
            task = action();

            // The null task is reported after the try, so the catch clauses below cannot turn the misuse into an assertion failure.
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new AssertionFailedException(
                message ?? $"Expected {typeof(TException).Name} but got {ex.GetType().Name}.",
                ex);
        }

        if (task is null)
        {
            throw new ArgumentException(NullTaskMessage, nameof(action));
        }

        throw new AssertionFailedException(
            message ?? $"Expected {typeof(TException).Name} but no exception was thrown.");
    }

    /// <summary>
    /// Verifies that an action throws exactly <typeparamref name="TException"/>. A derived type fails.
    /// </summary>
    /// <typeparam name="TException">The required exception type.</typeparam>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional failure message.</param>
    /// <returns>The original exception.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the action is null.</exception>
    /// <exception cref="AssertionFailedException">Thrown when no exception or a different type is thrown.</exception>
    public static TException ThrowsExactly<TException>(Action action, string? message = null)
        where TException : Exception =>
        RequireExactException(Throws<TException>(action, message), message);

    /// <summary>
    /// Verifies that an asynchronous action throws exactly <typeparamref name="TException"/>. A derived type fails.
    /// </summary>
    /// <typeparam name="TException">The required exception type.</typeparam>
    /// <param name="action">The asynchronous action to execute.</param>
    /// <param name="message">Optional failure message.</param>
    /// <returns>A task whose result is the original exception.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the action is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the action returns a null task.</exception>
    /// <exception cref="AssertionFailedException">Thrown when no exception or a different type is thrown.</exception>
    public static async Task<TException> ThrowsExactlyAsync<TException>(Func<Task> action, string? message = null)
        where TException : Exception =>
        RequireExactException(await ThrowsAsync<TException>(action, message).ConfigureAwait(false), message);

    /// <summary>
    /// Verifies that an action throws <typeparamref name="TException"/> or a derived type
    /// for the parameter with the given name.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="paramName">The expected <see cref="ArgumentException.ParamName"/>.</param>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The exception that was thrown.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the exception is missing, has another type or names another parameter.</exception>
    public static TException Throws<TException>(string? paramName, Action action, string? message = null)
        where TException : ArgumentException =>
        RequireParamName(Throws<TException>(action, message), paramName, message);

    /// <summary>
    /// Verifies that an asynchronous action throws <typeparamref name="TException"/> or a derived type
    /// for the parameter with the given name.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="paramName">The expected <see cref="ArgumentException.ParamName"/>.</param>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>A task whose result is the exception that was thrown.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the exception is missing, has another type or names another parameter.</exception>
    public static async Task<TException> ThrowsAsync<TException>(string? paramName, Func<Task> action, string? message = null)
        where TException : ArgumentException =>
        RequireParamName(await ThrowsAsync<TException>(action, message).ConfigureAwait(false), paramName, message);

    /// <summary>
    /// Verifies that an action throws exactly <typeparamref name="TException"/>
    /// for the parameter with the given name.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="paramName">The expected <see cref="ArgumentException.ParamName"/>.</param>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The exception that was thrown.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the exception is missing, has another type or names another parameter.</exception>
    public static TException ThrowsExactly<TException>(string? paramName, Action action, string? message = null)
        where TException : ArgumentException =>
        RequireParamName(ThrowsExactly<TException>(action, message), paramName, message);

    /// <summary>
    /// Verifies that an asynchronous action throws exactly <typeparamref name="TException"/>
    /// for the parameter with the given name.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="paramName">The expected <see cref="ArgumentException.ParamName"/>.</param>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>A task whose result is the exception that was thrown.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the exception is missing, has another type or names another parameter.</exception>
    public static async Task<TException> ThrowsExactlyAsync<TException>(string? paramName, Func<Task> action, string? message = null)
        where TException : ArgumentException =>
        RequireParamName(await ThrowsExactlyAsync<TException>(action, message).ConfigureAwait(false), paramName, message);

    private static TException RequireParamName<TException>(TException exception, string? paramName, string? message)
        where TException : ArgumentException
    {
        if (exception.ParamName != paramName)
        {
            throw new AssertionFailedException(
                message ?? $"Expected {typeof(TException).Name} for parameter {DescribeValue(paramName)} " +
                    $"but it names {DescribeValue(exception.ParamName)}.",
                exception);
        }

        return exception;
    }

    private static TException RequireExactException<TException>(TException exception, string? message)
        where TException : Exception
    {
        if (exception.GetType() != typeof(TException))
        {
            throw new AssertionFailedException(
                message ?? $"Expected exactly {typeof(TException).FullName} but got {exception.GetType().FullName}.",
                exception);
        }

        return exception;
    }

    /// <summary>
    /// Verifies that an action does not throw any exception.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="action"/> is null.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the action throws a non-control-flow exception.</exception>
    /// <remarks>
    /// Exceptions that the test engine handles specially are excluded by the catch filter, so
    /// they propagate unchanged (keeping their original stack) rather than being wrapped, and
    /// this assertion stays transparent to the runtime: runtime skips
    /// (<see cref="TestSkippedException"/>), cancellation (<see cref="OperationCanceledException"/>,
    /// including the derived <see cref="TaskCanceledException"/>), an inner
    /// <see cref="AssertionFailedException"/> (its original formatted message is preserved),
    /// and critical fail-fast exceptions (out-of-memory, stack overflow, thread abort, and
    /// access violation, per the shared critical-exception check). Cancellation propagates
    /// unconditionally because the engine decides timeout-versus-failure from its own timeout
    /// token state, not from the exception, so the outcome matches a bare test body throwing
    /// the same exception.
    /// </remarks>
    public static void DoesNotThrow(Action action, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            action();
        }
        catch (Exception ex) when (IsUnexpectedFailure(ex))
        {
            throw new AssertionFailedException(
                message ?? $"Expected no exception but got {ex.GetType().Name}: {Internal.Diagnostics.Message(ex)}",
                ex);
        }
    }

    /// <summary>
    /// Verifies that an asynchronous action does not throw any exception.
    /// </summary>
    /// <param name="action">The asynchronous action to execute.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="action"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="action"/> returns a null task.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the action throws a non-control-flow exception.</exception>
    /// <remarks>
    /// Exceptions that the test engine handles specially are excluded by the catch filter, so
    /// they propagate unchanged (keeping their original stack) rather than being wrapped, and
    /// this assertion stays transparent to the runtime: runtime skips
    /// (<see cref="TestSkippedException"/>), cancellation (<see cref="OperationCanceledException"/>,
    /// including the derived <see cref="TaskCanceledException"/>), an inner
    /// <see cref="AssertionFailedException"/> (its original formatted message is preserved),
    /// and critical fail-fast exceptions (out-of-memory, stack overflow, thread abort, and
    /// access violation, per the shared critical-exception check). Cancellation propagates
    /// unconditionally because the engine decides timeout-versus-failure from its own timeout
    /// token state, not from the exception, so the outcome matches a bare test body throwing
    /// the same exception.
    /// </remarks>
    public static async Task DoesNotThrowAsync(Func<Task> action, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        Task? task = null;
        try
        {
            task = action();

            // The null task is reported after the try, so the catch clause below cannot turn the misuse into an assertion failure.
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsUnexpectedFailure(ex))
        {
            throw new AssertionFailedException(
                message ?? $"Expected no exception but got {ex.GetType().Name}: {Internal.Diagnostics.Message(ex)}",
                ex);
        }

        if (task is null)
        {
            throw new ArgumentException(NullTaskMessage, nameof(action));
        }
    }

    /// <summary>
    /// Runs an action and returns the exception it throws, or null when it completes.
    /// Runtime skips and critical exceptions such as out-of-memory are not caught.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <returns>The exception, or null.</returns>
    public static Exception? RecordException(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            action();
            return null;
        }
        catch (Exception ex) when (IsRecordable(ex))
        {
            return ex;
        }
    }

    /// <summary>
    /// Runs an asynchronous action and returns the exception it throws, or null when it completes.
    /// Runtime skips and critical exceptions such as out-of-memory are not caught.
    /// </summary>
    /// <param name="action">The asynchronous action to execute.</param>
    /// <returns>A task whose result is the exception, or null.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="action"/> returns a null task.</exception>
    public static async Task<Exception?> RecordExceptionAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Task? task;
        try
        {
            task = action();
            if (task is not null)
            {
                await task.ConfigureAwait(false);
                return null;
            }
        }
        catch (Exception ex) when (IsRecordable(ex))
        {
            return ex;
        }

        throw new ArgumentException(NullTaskMessage, nameof(action));
    }

    private static bool IsRecordable(Exception ex) =>
        ex is not TestSkippedException && !Internal.ExceptionHelper.IsCriticalFailure(ex);

    private const string NullTaskMessage = "The action delegate returned a null Task.";

    // Skips, cancellation and critical exceptions steer the test engine, so they must pass through unwrapped.
    private static bool IsUnexpectedFailure(Exception ex) =>
        ex is not TestSkippedException
            and not OperationCanceledException
            and not AssertionFailedException
        && !Internal.ExceptionHelper.IsCriticalFailure(ex);
}
