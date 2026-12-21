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

    internal static TestNode CreateWithOwnedProperties(
        TestCaseDescriptor descriptor,
        List<IProperty> properties,
        bool includeTrx)
    {
        if (includeTrx)
        {
            properties.Add(new TrxFullyQualifiedTypeNameProperty(descriptor.TestClass.FullName ?? descriptor.TestClass.Name));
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
                var trace = exception.InnerException is null ? exception.StackTrace : exception.ToString();
                properties.Add(new TrxExceptionProperty(exception.Message, trace ?? string.Empty));
            }
        }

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

        return new TestNode
        {
            Uid = new TestNodeUid(descriptor.Id.Value),
            DisplayName = descriptor.DisplayName,
            Properties = new PropertyBag(properties)
        };
    }
}
