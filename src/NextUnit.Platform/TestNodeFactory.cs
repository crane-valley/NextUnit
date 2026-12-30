using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal static class TestNodeFactory
{
    internal static TestNode CreateDetailed(
        TestCaseDescriptor descriptor,
        IEnumerable<IProperty>? executionProperties = null,
        bool includeTrx = false) =>
        CreateDetailed(descriptor, executionProperties?.ToList() ?? [], TrxClassName(descriptor, includeTrx));

    internal static TestNode CreateForDiscovery(
        TestCaseDescriptor descriptor, bool includeTrx, bool includeLocation)
    {
        var className = TrxClassName(descriptor, includeTrx);
        var metadata = descriptor.MethodMetadata;
        var method = metadata is null ? null : MethodIdentifier(descriptor, metadata);
        if (DiagnosticPolicy.Shared)
        {
            return SharedNode(descriptor.Id.Value, DiscoveredTestNodeStateProperty.CachedInstance, method, className);
        }

        List<IProperty> properties = [DiscoveredTestNodeStateProperty.CachedInstance];
        if (method is not null)
        {
            properties.Add(method);
        }

        // JSON consumers know the project directory. IDEs may resolve a relative path elsewhere.
        if (includeLocation && metadata is { FilePath: { Length: > 0 } path, LineNumber: > 0 })
        {
            var start = new LinePosition(metadata.LineNumber - 1, 0);
            properties.Add(new TestFileLocationProperty(path, new LinePositionSpan(start, start)));
        }

        return CreateDetailed(descriptor, properties, className);
    }

    internal static TestNode CreateShared(in SharedTestResult result)
    {
        // The host owns each exception and can mutate its Data after publication.
        var error = result.Outcome is TestOutcome.Failed or TestOutcome.Error
            ? new InvalidOperationException(result.Reason)
            : null;
        var state = CreateState(result, error, result.Reason);
        return SharedNode(result.Identity.Uid, state, Timing(result), result.ClassName);
    }

    // Only discovery supplies a method identifier. Execution supplies timing instead.
    private static TestNode SharedNode(string uid, TestNodeStateProperty state, IProperty? detail, string? className)
    {
        var failure = className is not null && state is FailedTestNodeStateProperty or ErrorTestNodeStateProperty;
        var properties = new IProperty[1 + (detail is null ? 0 : 1) + (className is null ? 0 : 1) + (failure ? 1 : 0)];
        properties[0] = state;
        var index = 1;
        if (detail is not null)
        {
            properties[index++] = detail;
        }
        if (className is not null)
        {
            properties[index++] = new TrxFullyQualifiedTypeNameProperty(className);
            if (failure)
            {
                properties[index] = new TrxExceptionProperty(DiagnosticPolicy.Omitted, string.Empty);
            }
        }

        return new TestNode { Uid = new TestNodeUid(uid), DisplayName = uid, Properties = new PropertyBag(properties) };
    }

    internal static TimingProperty? Timing(in SharedTestResult result) => result.WasExecuted
        ? new TimingProperty(new TimingInfo(result.StartTime, result.StartTime + result.Duration, result.Duration))
        : null;

    internal static TestNodeStateProperty CreateState(in SharedTestResult result, Exception? error, string? message) =>
        result.Outcome switch
        {
            TestOutcome.Passed => PassedTestNodeStateProperty.CachedInstance,
            TestOutcome.Skipped => new SkippedTestNodeStateProperty(message ?? "Test was skipped"),
            TestOutcome.Failed => new FailedTestNodeStateProperty(error!, FailureDescription(result.Identity, message!)),
            TestOutcome.Error => new ErrorTestNodeStateProperty(error!, FailureDescription(result.Identity, message!)),
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };

    private static string FailureDescription(TestIdentity identity, string message)
    {
        var kind = TestSelection.Kind(identity);
        if (kind == SelectionKind.Unavailable)
        {
            return message;
        }

        if (kind == SelectionKind.Position)
        {
            message += Environment.NewLine + TestSelection.PositionAdvice;
        }

        var label = identity.DeferredGroupUid is null ? "Test UID" : "Deferred group UID (all rows)";
        return $"{message}{Environment.NewLine}{label}: {identity.DeferredGroupUid ?? identity.Uid}";
    }

    private static string? TrxClassName(TestCaseDescriptor descriptor, bool includeTrx) =>
        includeTrx ? descriptor.TestClass.FullName ?? descriptor.TestClass.Name : null;

    internal static TestNode CreateDetailed(TestCaseDescriptor descriptor, List<IProperty> properties, string? className)
    {
        if (className is not null)
        {
            properties.Add(new TrxFullyQualifiedTypeNameProperty(className));
            if (descriptor.Categories.Count > 0)
            {
                properties.Add(new TrxCategoriesProperty([.. descriptor.Categories]));
            }

            var exception = properties.OfType<TestNodeStateProperty>().FirstOrDefault() switch
            {
                FailedTestNodeStateProperty failed => failed.Exception,
                ErrorTestNodeStateProperty error => error.Exception,
                _ => null
            };
            if (exception is not null)
            {
                properties.Add(new TrxExceptionProperty(Diagnostics.Message(exception), Diagnostics.StackTrace(exception) ?? string.Empty));
            }
        }

        AddMetadata(properties, descriptor);
        return new TestNode
        {
            Uid = new TestNodeUid(descriptor.Id.Value),
            DisplayName = descriptor.DisplayName,
            Properties = new PropertyBag(properties)
        };
    }

    private static void AddMetadata(List<IProperty> properties, TestCaseDescriptor descriptor)
    {
        foreach (var category in descriptor.Categories)
        {
            properties.Add(new TestMetadataProperty("Category", category));
        }

        foreach (var tag in descriptor.Tags)
        {
            properties.Add(new TestMetadataProperty("Tag", tag));
        }

        if (descriptor.SkipReason is not null)
        {
            properties.Add(new TestMetadataProperty("SkipReason", descriptor.SkipReason));
        }
    }

    private static TestMethodIdentifierProperty MethodIdentifier(
        TestCaseDescriptor descriptor, TestMethodMetadata metadata)
    {
        var type = descriptor.TestClass;
        var typeName = type.FullName ?? type.Name;
        if (type.Namespace is { Length: > 0 } ns && typeName.StartsWith(ns + ".", StringComparison.Ordinal))
        {
            typeName = typeName[(ns.Length + 1)..];
        }

        return new TestMethodIdentifierProperty(
            type.Assembly.FullName ?? string.Empty, type.Namespace ?? string.Empty,
            typeName, descriptor.MethodName, metadata.MethodArity,
            metadata.ParameterTypeFullNames.ToArray(), metadata.ReturnTypeFullName);
    }
}
