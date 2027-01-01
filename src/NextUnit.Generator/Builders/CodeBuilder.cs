using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Formatters;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Builders;

internal static class CodeBuilder
{
    internal static string EscapeIdentifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    public static string BuildStaticTestDelegate(TestMethodDescriptor test, EquatableArray<ConstantValue>? arguments)
    {
        var (invocation, locals) = BuildStaticInvocation(test, arguments);
        return BuildMethodDelegate(
            "instance, ct", invocation, test.ReturnKind, test.FullyQualifiedTypeName, test.MethodName, locals);
    }

    public static string BuildStaticTestStatements(TestMethodDescriptor test, EquatableArray<ConstantValue>? arguments)
    {
        var (invocation, locals) = BuildStaticInvocation(test, arguments);
        var (statements, result) = BuildMethodBody(
            invocation, test.ReturnKind, test.FullyQualifiedTypeName, test.MethodName, locals);
        return $"{statements}return {result};";
    }

    private static (string Invocation, string? Locals) BuildStaticInvocation(
        TestMethodDescriptor test,
        EquatableArray<ConstantValue>? arguments)
    {
        var locals = test.HasOverloads ? new StringBuilder() : null;
        var argsBuilder = new StringBuilder();
        for (var i = 0; i < arguments.GetValueOrDefault().Length; i++)
        {
            if (i > 0)
            {
                argsBuilder.Append(", ");
            }

            var param = i < test.Parameters.Length ? test.Parameters[i] : null;
            var literal = ArgumentFormatter.FormatArgumentValue(arguments.GetValueOrDefault()[i], param);
            if (locals is not null && param is not null)
            {
                // Bind the declared overload while retaining C# implicit conversion checks.
                locals.Append($"{param.TypeofName} arg{i} = {literal}; ");
                argsBuilder.Append($"arg{i}");
            }
            else
            {
                argsBuilder.Append(literal);
            }
        }

        if (test.AcceptsCancellationToken)
        {
            if (argsBuilder.Length > 0)
            {
                argsBuilder.Append(", ");
            }

            argsBuilder.Append("ct");
        }

        var target = test.IsStatic
            ? $"{test.FullyQualifiedTypeName}.{EscapeIdentifier(test.MethodName)}"
            : $"(({test.FullyQualifiedTypeName})instance).{EscapeIdentifier(test.MethodName)}";
        return ($"{target}({argsBuilder})", locals?.ToString());
    }

    public static string BuildRuntimeParameterizedTestMethodDelegate(TestMethodDescriptor test) =>
        BuildMethodDelegate(
            "instance, arguments, ct",
            BuildRuntimeInvocation(test),
            test.ReturnKind,
            test.FullyQualifiedTypeName,
            test.MethodName);

    public static string BuildRuntimeTestStatements(TestMethodDescriptor test)
    {
        var (statements, result) = BuildMethodBody(
            BuildRuntimeInvocation(test), test.ReturnKind, test.FullyQualifiedTypeName, test.MethodName, locals: null);
        return $"{statements}return {result};";
    }

    private static string BuildRuntimeInvocation(TestMethodDescriptor test)
    {
        var arguments = new StringBuilder();
        var runtimeArgumentIndex = 0;

        for (var parameterIndex = 0; parameterIndex < test.Parameters.Length; parameterIndex++)
        {
            var parameter = test.Parameters[parameterIndex];
            var isCancellationToken =
                parameterIndex == test.Parameters.Length - 1 &&
                test.AcceptsCancellationToken;

            if (arguments.Length > 0)
            {
                arguments.Append(", ");
            }

            if (isCancellationToken)
            {
                arguments.Append("ct");
                continue;
            }

            var typeName = parameter.TypeofName;
            arguments.Append(
                $"global::NextUnit.Internal.ArgumentConverter.Convert<{typeName}>(arguments[{runtimeArgumentIndex}], {AttributeHelper.ToLiteral(parameter.Name)}, {AttributeHelper.ToLiteral(test.MethodName)})");
            runtimeArgumentIndex++;
        }

        var target = test.IsStatic
            ? $"{test.FullyQualifiedTypeName}.{EscapeIdentifier(test.MethodName)}"
            : $"(({test.FullyQualifiedTypeName})instance).{EscapeIdentifier(test.MethodName)}";
        return $"{target}({arguments})";
    }

    public static string BuildTestClassFactory(
        string typeName,
        TestClassConstructorKind constructorKind,
        bool requiresInstance) =>
        "static (output, context) => " + (requiresInstance ? BuildInstanceExpression(typeName, constructorKind) : "null!");

    public static string BuildInstanceExpression(string typeName, TestClassConstructorKind constructorKind)
    {
        if (constructorKind == TestClassConstructorKind.Uninstantiable)
        {
            return BuildUnconstructableInstance(
                $"Test class '{typeName}' is abstract and cannot be instantiated, but a test in it needs " +
                "an instance -- either the test itself, or a test-scoped or class-scoped instance " +
                "lifecycle hook it declares or inherits. Make the hook static, or move the test to a " +
                "concrete class.");
        }

        if (constructorKind == TestClassConstructorKind.None)
        {
            return BuildUnconstructableInstance(
                $"Test class '{typeName}' has no public constructor that NextUnit can call, but a test in it " +
                "needs an instance -- either the test itself, or a test-scoped or class-scoped instance " +
                "lifecycle hook it declares or inherits. Make the hook static, or add a public constructor.");
        }

        return constructorKind switch
        {
            TestClassConstructorKind.Parameterless => $"new {typeName}()",
            TestClassConstructorKind.Context => $"new {typeName}(context)",
            TestClassConstructorKind.Output => $"new {typeName}(output)",
            TestClassConstructorKind.ContextAndOutput => $"new {typeName}(context, output)",
            TestClassConstructorKind.OutputAndContext => $"new {typeName}(output, context)",
            _ => "null!"
        };
    }

    // Without a factory, the runtime falls back to reflection and its error names no test.
    private static string BuildUnconstructableInstance(string message) =>
        "throw new global::System.InvalidOperationException(" +
        AttributeHelper.ToLiteral(message) +
        ")";

    public static string? BuildParameterSourceExpression(ParameterDataSourceDescriptor source, string testClassName) =>
        source.UnreachableMemberTypeName is { } unreachableTypeName
            ? BuildUnreachableDataSource(unreachableTypeName, source.MemberName!)
            : BuildMemberExpression(
                source.DeclaringTypeName ?? source.MemberTypeName ?? testClassName, source.MemberName!, source.MemberKind);

    private static string? BuildMemberExpression(string typeName, string memberName, DataSourceMemberKind memberKind) =>
        memberKind == DataSourceMemberKind.Unknown
            ? null
            : $"(object?){BuildMemberAccess(typeName, memberName, memberKind)}";

    // Only the declaring type binds an inherited source. Row IDs keep the type named by the attribute.
    private static string GetAccessType(TestDataSource source, string testClassName) =>
        source.DeclaringTypeName ?? source.MemberTypeName ?? testClassName;

    public static string? BuildTestDataSourceExpression(TestDataSource source, string testClassName)
    {
        if (source.UnreachableMemberTypeName is { } unreachableTypeName)
        {
            return BuildUnreachableDataSource(unreachableTypeName, source.MemberName);
        }

        if (source.Shape != DataSourceShape.Sync || source.MemberKind == DataSourceMemberKind.Unknown)
        {
            return null;
        }

        var typeName = GetAccessType(source, testClassName);
        return source.RowTypeName is { } rowTypeName
            ? "global::NextUnit.Internal.DataSourceAdapter.FromEnumerable" +
                $"<{rowTypeName}>({BuildMemberAccess(typeName, source.MemberName, source.MemberKind)})"
            : BuildMemberExpression(typeName, source.MemberName, source.MemberKind);
    }

    private static string BuildMemberAccess(
        string typeName,
        string memberName,
        DataSourceMemberKind memberKind) =>
        memberKind == DataSourceMemberKind.Method
            ? $"{typeName}.{EscapeIdentifier(memberName)}()"
            : $"{typeName}.{EscapeIdentifier(memberName)}";

    public static string? BuildAsyncTestDataSourceExpression(TestDataSource source, string testClassName)
    {
        if (source.MemberKind == DataSourceMemberKind.Unknown)
        {
            return null;
        }

        var rowTypeName = source.RowTypeName;
        var arguments = source.AcceptsCancellationToken ? "ct" : "";
        var access = $"{GetAccessType(source, testClassName)}.{EscapeIdentifier(source.MemberName)}" +
            (source.MemberKind == DataSourceMemberKind.Method ? $"({arguments})" : "");

        return source.Shape switch
        {
            DataSourceShape.AsyncEnumerable =>
                $"global::NextUnit.Internal.AsyncDataSourceAdapter.FromAsyncEnumerableAsync{FormatRowTypeArgument(rowTypeName)}({access}, ct)",
            DataSourceShape.TaskOfCollection =>
                $"global::NextUnit.Internal.AsyncDataSourceAdapter.FromTaskAsync({access},{FormatRowReaderArgument(rowTypeName)} ct)",
            DataSourceShape.ValueTaskOfCollection =>
                $"global::NextUnit.Internal.AsyncDataSourceAdapter.FromTaskAsync(({access}).AsTask(),{FormatRowReaderArgument(rowTypeName)} ct)",
            _ => null
        };
    }

    // C# cannot infer the collection type once the row type is written, so the row type goes here.
    private static string FormatRowReaderArgument(string? rowTypeName) =>
        rowTypeName is null
            ? ""
            : $" static rows => global::NextUnit.Internal.DataSourceAdapter.FromEnumerable<{rowTypeName}>(rows),";

    // Inference fails with CS0411 when a source implements IAsyncEnumerable<T> more than once.
    private static string FormatRowTypeArgument(string? rowTypeName) =>
        rowTypeName is null ? "" : $"<{rowTypeName}>";

    // Without a provider, the runtime would read a same-named member of the test class instead.
    private static string BuildUnreachableDataSource(string typeName, string memberName) =>
        "throw new global::System.InvalidOperationException(" +
        AttributeHelper.ToLiteral(
            $"Data source '{memberName}' on '{typeName}' is not accessible from " +
            "the generated test registry. Make it public, or internal in the test assembly. See NU0020.") +
        ")";

    // The shared store disposes what its factory returns, so only the read may be wrapped.
    public static string? BuildRowReaderExpression(string? rowTypeName) =>
        rowTypeName is null
            ? null
            : "global::NextUnit.Internal.DataSourceAdapter.FromEnumerable" +
                $"<{rowTypeName}>((global::System.Collections.Generic.IEnumerable<{rowTypeName}>)source)";

    public static string BuildLifecycleMethodDelegate(
        string typeName,
        string methodName,
        bool isStatic,
        MethodReturnKind returnKind,
        bool acceptsCancellationToken)
    {
        var target = isStatic
            ? $"{typeName}.{EscapeIdentifier(methodName)}"
            : $"(({typeName})instance).{EscapeIdentifier(methodName)}";
        var arguments = acceptsCancellationToken ? "ct" : "";
        var invocation = $"{target}({arguments})";

        return BuildMethodDelegate(
            "instance, ct",
            invocation,
            returnKind,
            typeName,
            methodName);
    }

    private static string BuildMethodDelegate(
        string parameters,
        string invocation,
        MethodReturnKind returnKind,
        string typeName,
        string methodName,
        string? locals = null)
    {
        var (statements, result) = BuildMethodBody(invocation, returnKind, typeName, methodName, locals);
        return string.IsNullOrEmpty(statements)
            ? $"static ({parameters}) => {result}"
            : $"static ({parameters}) => {{ {statements}return {result}; }}";
    }

    private static (string? Statements, string Result) BuildMethodBody(
        string invocation,
        MethodReturnKind returnKind,
        string typeName,
        string methodName,
        string? locals) => returnKind switch
        {
            MethodReturnKind.Void => ($"{locals}{invocation}; ", "global::System.Threading.Tasks.Task.CompletedTask"),
            MethodReturnKind.Task => (locals, invocation),
            MethodReturnKind.ValueTask => (locals, $"{invocation}.AsTask()"),
            _ => (null, $"global::System.Threading.Tasks.Task.FromException(new global::System.InvalidOperationException({AttributeHelper.ToLiteral($"Method '{typeName}.{methodName}' has an unsupported return type.")}))")
        };

    public static string BuildDependenciesLiteral(EquatableArray<string> dependencies)
    {
        if (dependencies.IsDefaultOrEmpty)
        {
            return "global::System.Array.Empty<global::NextUnit.Internal.TestCaseId>()";
        }

        var builder = new StringBuilder();
        builder.Append("new global::NextUnit.Internal.TestCaseId[] { ");

        for (var i = 0; i < dependencies.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append($"new global::NextUnit.Internal.TestCaseId({AttributeHelper.ToLiteral(dependencies[i])})");
        }

        builder.Append(" }");
        return builder.ToString();
    }

    public static string BuildStringArrayLiteral(EquatableArray<string> strings)
    {
        if (strings.IsDefaultOrEmpty)
        {
            return "EmptyStrings";
        }

        var builder = new StringBuilder();
        builder.Append("new string[] { ");

        for (var i = 0; i < strings.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(AttributeHelper.ToLiteral(strings[i]));
        }

        builder.Append(" }");
        return builder.ToString();
    }

    public static string BuildParameterTypesLiteral(EquatableArray<ParameterDescriptor> parameters)
    {
        if (parameters.IsDefaultOrEmpty)
        {
            return "EmptyTypes";
        }

        var builder = new StringBuilder();
        builder.Append("new global::System.Type[] { ");

        for (var i = 0; i < parameters.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append($"typeof({parameters[i].TypeofName})");
        }

        builder.Append(" }");
        return builder.ToString();
    }

    public static string BuildDependencyInfosLiteral(EquatableArray<DependencyDescriptor> dependencyInfos)
    {
        if (dependencyInfos.IsDefaultOrEmpty)
        {
            return "global::System.Array.Empty<global::NextUnit.Internal.DependencyInfo>()";
        }

        var builder = new StringBuilder();
        builder.Append("new global::NextUnit.Internal.DependencyInfo[] { ");

        for (var i = 0; i < dependencyInfos.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            var dep = dependencyInfos[i];
            builder.Append($"new global::NextUnit.Internal.DependencyInfo {{ DependsOnId = new global::NextUnit.Internal.TestCaseId({AttributeHelper.ToLiteral(dep.DependsOnId)}), ProceedOnFailure = {LiteralFormatter.Bool(dep.ProceedOnFailure)} }}");
        }

        builder.Append(" }");
        return builder.ToString();
    }
}
