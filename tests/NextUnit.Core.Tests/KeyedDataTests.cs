namespace NextUnit.Core.Tests;

public sealed class KeyedDataTests
{
    [Test]
    public void Constructor_AcceptsPublicLabelsAndRejectsReservedSyntax()
    {
        var key = new string('x', 64);
        Assert.Equal(key, new KeyedDataAttribute(key).Key);
        foreach (var invalid in new[] { null, "", key + "x", "a b", "a/b", "a#0", "[1]", "a:b", "a\n", "é" })
        {
            var error = Assert.Throws<ArgumentException>(() => new KeyedDataAttribute(invalid!));
            Assert.Equal("key", error.ParamName);
        }
    }

    [Test, KeyedData("a-1"), KeyedData("A-1"), KeyedData("other_key"), Repeat(2)]
    public async Task DeclaredKeysArePassedToEachAttemptAsync(string key, CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        var context = TestContext.Current!;
        Assert.Equal(key, context.Arguments![0]);
        Assert.True(key is "a-1" or "A-1" or "other_key");
        Assert.True(context.RepeatIndex is 0 or 1);
    }
}
