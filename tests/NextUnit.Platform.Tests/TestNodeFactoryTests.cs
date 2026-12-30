using Microsoft.Testing.Platform.Extensions.Messages;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestNodeFactoryTests
{
    [Test]
    public void CreateForDiscovery_ReportsTheDeclarationAndKeepsRelativeLocationsOptIn()
    {
        var test = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Add[0]"),
            DisplayName = "row 1",
            MethodName = "Add",
            TestClass = typeof(Example),
            MethodMetadata = new TestMethodMetadata
            {
                ParameterTypeFullNames = ["System.Int32", "System.Threading.CancellationToken"],
                ReturnTypeFullName = "System.Threading.Tasks.Task`1<System.Int32>",
                FilePath = "Tests/Addition.cs",
                LineNumber = 12
            }
        };
        var copy = test.WithSkipReason("manual");
        Assert.Same(test.MethodMetadata, copy.MethodMetadata);
        var node = TestNodeFactory.CreateForDiscovery(copy, includeTrx: false, includeLocation: true);
        var method = Assert.Single(node.Properties.OfType<TestMethodIdentifierProperty>());
        Assert.Equal(typeof(Example).Assembly.FullName, method.AssemblyFullName);
        Assert.Equal("NextUnit.Platform.Tests", method.Namespace);
        Assert.Equal("TestNodeFactoryTests+Example", method.TypeName);
        Assert.Equal("Add", method.MethodName);
        Assert.Equal("System.Threading.Tasks.Task`1<System.Int32>", method.ReturnTypeFullName);
        Assert.Equal(new[] { "System.Int32", "System.Threading.CancellationToken" }, method.ParameterTypeFullNames);
        var file = Assert.Single(node.Properties.OfType<TestFileLocationProperty>());
        Assert.Equal("Tests/Addition.cs", file.FilePath);
        Assert.Equal(11, file.LineSpan.Start.Line);

        var ide = TestNodeFactory.CreateForDiscovery(copy, includeTrx: false, includeLocation: false);
        Assert.Single(ide.Properties.OfType<TestMethodIdentifierProperty>());
        Assert.Empty(ide.Properties.OfType<TestFileLocationProperty>());
    }

    [Test]
    public void Create_PreservesMethodIdentityWithoutInventingAMissingLocation()
    {
        var descriptor = new TestCaseDescriptor
        {
            TestClass = typeof(Example),
            Id = new TestCaseId("Tests.Run"),
            DisplayName = "Run",
            MethodName = "Run",
            MethodMetadata = new TestMethodMetadata()
        };
        var discovery = TestNodeFactory.CreateForDiscovery(descriptor, includeTrx: false, includeLocation: true);
        Assert.Equal("Run", Assert.Single(discovery.Properties.OfType<TestMethodIdentifierProperty>()).MethodName);
        Assert.Empty(discovery.Properties.OfType<TestFileLocationProperty>());

        var legacy = TestNodeFactory.CreateForDiscovery(
            new TestCaseDescriptor { Id = new TestCaseId("Tests.Legacy"), DisplayName = "Legacy" },
            includeTrx: false, includeLocation: true);
        Assert.Empty(legacy.Properties.OfType<TestMethodIdentifierProperty>());
        Assert.Empty(legacy.Properties.OfType<TestFileLocationProperty>());
    }

    [Test]
    public void Create_KeepsTheSameTrxMethodNamingForPassingAndFailingRows()
    {
        var test = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Add[0]"),
            DisplayName = "Add(1, 2)",
            TestClass = typeof(Example),
            MethodName = "Add",
            MethodMetadata = new TestMethodMetadata { FilePath = "Calc.cs", LineNumber = 5 }
        };
        var discovery = TestNodeFactory.CreateForDiscovery(test, includeTrx: true, includeLocation: true);
        Assert.Single(discovery.Properties.OfType<TestMethodIdentifierProperty>());
        var pass = TestNodeFactory.CreateDetailed(test, [PassedTestNodeStateProperty.CachedInstance], includeTrx: true);
        var fail = TestNodeFactory.CreateDetailed(test, [new FailedTestNodeStateProperty(new Exception("failure"))], includeTrx: true);
        Assert.Empty(pass.Properties.OfType<TestMethodIdentifierProperty>());
        Assert.Empty(fail.Properties.OfType<TestMethodIdentifierProperty>());
        Assert.Empty(fail.Properties.OfType<TestFileLocationProperty>());
    }

    private sealed class Example;

    [Test]
    public void Create_LeavesCallerPropertiesIntactAndPreservesOwnedMetadata()
    {
        var test = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Pass"),
            DisplayName = "Pass",
            Categories = ["Smoke"]
        };
        var properties = new List<IProperty> { PassedTestNodeStateProperty.CachedInstance };
        var borrowed = TestNodeFactory.CreateDetailed(test, properties, includeTrx: true);
        Assert.Equal(1, properties.Count);
        var owned = TestNodeFactory.CreateDetailed(test, properties, test.TestClass.FullName);
        Assert.Equal(
            borrowed.Properties.AsEnumerable().Select(p => p.GetType()).ToArray(),
            owned.Properties.AsEnumerable().Select(p => p.GetType()).ToArray());
        Assert.Equal("Smoke", Assert.Single(owned.Properties.OfType<TestMetadataProperty>()).Value);
    }

    [Test]
    public void Create_PreservesIdentityAndFilterMetadata()
    {
        var descriptor = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Add:Rows[0]"),
            DisplayName = "row display name",
            Categories = ["Row", "Smoke"],
            Tags = ["Fast"],
            IsSkipped = true,
            SkipReason = "Tracked issue"
        };

        var node = TestNodeFactory.CreateDetailed(descriptor);
        var metadata = node.Properties
            .OfType<TestMetadataProperty>()
            .Select(property => (property.Key, property.Value))
            .ToArray();

        Assert.Equal(descriptor.Id.Value, node.Uid.Value);
        Assert.Equal(descriptor.DisplayName, node.DisplayName);
        Assert.Contains(("Category", "Row"), metadata);
        Assert.Contains(("Category", "Smoke"), metadata);
        Assert.Contains(("Tag", "Fast"), metadata);
        Assert.Contains(("SkipReason", "Tracked issue"), metadata);
    }
}
