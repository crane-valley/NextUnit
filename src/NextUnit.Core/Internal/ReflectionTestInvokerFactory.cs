using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace NextUnit.Internal;

internal static class ReflectionTestInvokerFactory
{
    public static TestMethodWithArgumentsDelegate? Create(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicMethods |
            DynamicallyAccessedMemberTypes.NonPublicMethods)]
        Type testClass,
        string methodName,
        Type[] parameterTypes)
    {
        var method = testClass.GetMethod(
            methodName,
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance |
            BindingFlags.Static,
            binder: null,
            types: parameterTypes,
            modifiers: null);

        if (method is null)
        {
            return null;
        }

        if (HasNestedTask(method.ReturnType))
        {
            return (_, _, _) => throw new InvalidOperationException($"Method '{method.Name}' returns a nested task.");
        }

        var acceptsCancellationToken =
            parameterTypes.Length > 0 &&
            parameterTypes[parameterTypes.Length - 1] == typeof(CancellationToken);

        return async (instance, arguments, cancellationToken) =>
        {
            object?[] actualArguments = arguments;
            if (acceptsCancellationToken && arguments.Length == parameterTypes.Length - 1)
            {
                actualArguments = new object?[arguments.Length + 1];
                arguments.CopyTo(actualArguments, 0);
                actualArguments[arguments.Length] = cancellationToken;
            }

            object? result;
            try
            {
                result = method.Invoke(method.IsStatic ? null : instance, actualArguments);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }

            if (result is Task task)
            {
                await ExceptionHelper.ObserveAsync(task).ConfigureAwait(false);
            }
            else if (result is ValueTask valueTask)
            {
                await ExceptionHelper.ObserveAsync(valueTask.AsTask()).ConfigureAwait(false);
            }
            else if (result is not null && TryGetValueTaskAsTask(result, out task))
            {
                await ExceptionHelper.ObserveAsync(task).ConfigureAwait(false);
            }
            else if (typeof(Task).IsAssignableFrom(method.ReturnType))
            {
                throw new InvalidOperationException($"Method '{method.Name}' returned a null Task.");
            }
        };
    }

    private static bool HasNestedTask(Type returnType)
    {
        for (Type? type = returnType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) ||
                type.GetGenericTypeDefinition() == typeof(ValueTask<>)))
            {
                var result = type.GetGenericArguments()[0];
                return typeof(Task).IsAssignableFrom(result) || result == typeof(ValueTask) ||
                    (result.IsGenericType && result.GetGenericTypeDefinition() == typeof(ValueTask<>));
            }
        }
        return false;
    }

    [DynamicDependency(nameof(ValueTask<int>.AsTask), typeof(ValueTask<>))]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2072",
        Justification = "DynamicDependency explicitly preserves ValueTask<T>.AsTask for every closed instantiation reached through this reflection fallback.")]
    private static bool TryGetValueTaskAsTask(object result, out Task task)
    {
        var resultType = result.GetType();
        if (!resultType.IsGenericType ||
            resultType.GetGenericTypeDefinition() != typeof(ValueTask<>))
        {
            task = null!;
            return false;
        }

        task = GetValueTaskAsTask(result, resultType);
        return true;
    }

    private static Task GetValueTaskAsTask(
        object result,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
        Type resultType)
    {
        return (Task)resultType
            .GetMethod(nameof(ValueTask<int>.AsTask), BindingFlags.Public | BindingFlags.Instance)!
            .Invoke(result, null)!;
    }
}
