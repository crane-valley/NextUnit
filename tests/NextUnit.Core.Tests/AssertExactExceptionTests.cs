namespace NextUnit.Core.Tests;

public sealed class AssertExactExceptionTests
{
    [Test]
    public void RequiresTheExactTypeAndPreservesTheException()
    {
        var error = new ArgumentNullException("input");
        Assert.Same(error, Assert.Throws<ArgumentException>(() => throw error));
        Assert.Same(error, Assert.ThrowsExactly<ArgumentNullException>(() => throw error));
        var failure = Assert.Throws<AssertionFailedException>(() =>
            Assert.ThrowsExactly<ArgumentException>(() => throw error));
        Assert.Same(error, failure.InnerException);
        Assert.Equal("Expected exactly System.ArgumentException but got System.ArgumentNullException.", failure.Message);
        Assert.Throws<AssertionFailedException>(() => Assert.ThrowsExactly<FormatException>(() => throw error));
        Assert.Throws<AssertionFailedException>(() => Assert.ThrowsExactly<Exception>(() => { }));
        Assert.Throws<ArgumentNullException>(() => Assert.ThrowsExactly<Exception>(null!));
    }

    [Test]
    public async Task ChecksSynchronousAndAsynchronousExceptionsFromTaskDelegatesAsync()
    {
        var error = new ArgumentNullException("input");
        Assert.Same(error, await Assert.ThrowsAsync<ArgumentException>(() => Task.FromException(error)));
        Assert.Same(error, await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => throw error));
        var calls = 0;
        async Task FailAsync()
        {
            calls++;
            await Task.Yield();
            throw error;
        }

        var failure = await Assert.ThrowsAsync<AssertionFailedException>(() =>
            Assert.ThrowsExactlyAsync<ArgumentException>(FailAsync, "wrong type"));
        Assert.Equal(1, calls);
        Assert.Same(error, failure.InnerException);
        Assert.Equal("wrong type", failure.Message);
        Assert.Same(error, await Assert.ThrowsExactlyAsync<ArgumentNullException>(FailAsync));
        await Assert.ThrowsAsync<AssertionFailedException>(() =>
            Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Assert.ThrowsExactlyAsync<Exception>(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => Assert.ThrowsExactlyAsync<Exception>(() => null!));
    }
}
