using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal static class TestNodeFactory
{
    public static TestNode Create(
        TestCaseDescriptor descriptor,
        IEnumerable<IProperty>? executionProperties = null,
        bool includeTrx = false) =>
        CreateWithOwnedProperties(descriptor, executionProperties?.ToList() ?? [], includeTrx);

    internal static TestNode CreateForDiscovery(
        TestCaseDescriptor descriptor, bool includeTrx, bool includeLocation)
    {
        List<IProperty> properties = [DiscoveredTestNodeStateProperty.CachedInstance];
        if (descriptor.MethodMetadata is { } metadata)
        {
            properties.Add(MethodIdentifier(descriptor, metadata));

            // JSON consumers know the project directory. An IDE may instead resolve a relative
            // file against its own working directory, which can point to the wrong source.
            if (includeLocation && !DiagnosticPolicy.Shared && metadata is { FilePath: { Length: > 0 } path, LineNumber: > 0 })
            {
                var start = new LinePosition(metadata.LineNumber - 1, 0);
                properties.Add(new TestFileLocationProperty(path, new LinePositionSpan(start, start)));
            }
        }

        return CreateWithOwnedProperties(descriptor, properties, includeTrx);
    }

    internal static TestNode CreateWithOwnedProperties(
        TestCaseDescriptor descriptor,
        List<IProperty> properties,
        bool includeTrx)
    {
        if (includeTrx)
        {
            properties.Add(new TrxFullyQualifiedTypeNameProperty(descriptor.TestClass.FullName ?? descriptor.TestClass.Name));
            if (!DiagnosticPolicy.Shared && descriptor.Categories.Count > 0)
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

        if (!DiagnosticPolicy.Shared)
        {
            AddMetadata(properties, descriptor);
        }

        return new TestNode
        {
            Uid = new TestNodeUid(descriptor.Id.Value),
            DisplayName = DiagnosticPolicy.Shared ? descriptor.Id.Value : descriptor.DisplayName,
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
