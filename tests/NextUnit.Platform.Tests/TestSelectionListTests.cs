using System.Text.Json;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestSelectionListTests
{
    [Test]
    public void Listing_RejectsAmbiguousOrLossyIdentitiesWithoutPublishing()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "selection.json");
            var missing = new TestSelectionList(path);
            Assert.Throws<InvalidOperationException>(() => missing.Save(CancellationToken.None));
            foreach (var invalid in new[] { "first", "bad\nuid", "bad\ud800" })
            {
                var list = new TestSelectionList(path);
                list.BeginDiscovery();
                list.Record([Plain("first"), Plain(invalid)]);
                var error = Assert.Throws<InvalidOperationException>(() => list.Save(CancellationToken.None));
                Assert.Contains("index 1", error.Message);
            }

            var multiple = new TestSelectionList(path);
            multiple.BeginDiscovery();
            multiple.Record([Plain("first")]);
            multiple.BeginDiscovery();
            multiple.Record([Plain("second")]);
            Assert.Throws<InvalidOperationException>(() => multiple.Save(CancellationToken.None));

            var canceled = new TestSelectionList(path);
            canceled.BeginDiscovery();
            canceled.Record([Plain("first")]);
            Assert.Throws<OperationCanceledException>(() => canceled.Save(new CancellationToken(canceled: true)));
            Assert.Empty(directory.EnumerateFileSystemInfos());

            var empty = new TestSelectionList(path);
            empty.BeginDiscovery();
            empty.Record([]);
            empty.Save(CancellationToken.None);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal(0, doc.RootElement.GetProperty("tests").GetArrayLength());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public void Listing_UsesDescriptorsAndNeverInfersIdentityFromUidText()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "selection.json");
            var list = new TestSelectionList(path);
            list.BeginDiscovery();
            var cases = new List<TestCaseDescriptor>
            {
                Plain("Test[0]😀"),
                new TestCaseDescriptor
                {
                    Id = new TestCaseId("Row[key-public]"),
                    TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
                },
                new TestCaseDescriptor { Id = new TestCaseId("Missing") }
            };
            list.Record(cases);
            cases.Clear();
            list.Save(CancellationToken.None);

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var tests = doc.RootElement.GetProperty("tests");
            Assert.Equal("Test[0]😀", tests[0].GetProperty("uid").GetString());
            Assert.Equal("test", tests[0].GetProperty("selection").GetString());
            Assert.True(tests[0].GetProperty("replayable").GetBoolean());
            Assert.Equal("position", tests[1].GetProperty("selection").GetString());
            Assert.False(tests[1].GetProperty("replayable").GetBoolean());
            Assert.Equal("unavailable", tests[2].GetProperty("selection").GetString());
            Assert.False(tests[2].GetProperty("replayable").GetBoolean());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static TestCaseDescriptor Plain(string uid) => new()
    {
        Id = new TestCaseId(uid),
        TestMethod = static (_, _) => Task.CompletedTask
    };
}
