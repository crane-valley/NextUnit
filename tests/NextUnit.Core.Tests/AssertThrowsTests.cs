namespace NextUnit.Core.Tests;

public class AssertThrowsTests
{
    [Test]
    public void Throws_ExpectedException_ReturnsException()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => throw new InvalidOperationException("boom"));
        Assert.Equal("boom", ex.Message);
    }

    [Test]
    public void Throws_DerivedException_MatchesBaseType()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => throw new ArgumentNullException("param"));
        Assert.NotNull(ex);
    }

    [Test]
    public void Throws_WrongExceptionType_ThrowsWithBothTypeNames()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Throws<InvalidOperationException>(
                () => throw new ArgumentException("wrong")));
        Assert.Contains("InvalidOperationException", ex.Message);
        Assert.Contains("ArgumentException", ex.Message);
    }

    [Test]
    public void Throws_BaseThrownWhenDerivedExpected_Throws()
    {
        Assert.Throws<AssertionFailedException>(
            () => Assert.Throws<ArgumentNullException>(
                () => throw new ArgumentException("base")));
    }

    [Test]
    public void Throws_NoException_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Throws<InvalidOperationException>(() => { }));
        Assert.Contains("no exception was thrown", ex.Message);
    }

    [Test]
    public void Throws_TwoArgStringOverload_TreatsStringAsCustomMessageNotExpectedMessage()
    {
        // The string binds to the failure message, not to an expected exception message.
        var ex = Assert.Throws<InvalidOperationException>(
            () => throw new InvalidOperationException("actual"), "totally different");
        Assert.Equal("actual", ex.Message);
    }

    [Test]
    public void Throws_TwoArgStringOverload_UsesStringAsFailureMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Throws<InvalidOperationException>(() => { }, "custom failure"));
        Assert.Equal("custom failure", ex.Message);
    }

    [Test]
    public async Task ThrowsAsync_ExpectedException_ReturnsExceptionAsync()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => throw new InvalidOperationException("async boom"));
        Assert.Equal("async boom", ex.Message);
    }

    [Test]
    public async Task ThrowsAsync_ExceptionAfterAwait_ReturnsExceptionAsync()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("async fault");
        });
        Assert.Equal("async fault", ex.Message);
    }

    [Test]
    public async Task ThrowsAsync_WrongExceptionType_ThrowsAsync()
    {
        await Assert.ThrowsAsync<AssertionFailedException>(
            () => Assert.ThrowsAsync<InvalidOperationException>(
                () => throw new ArgumentException("wrong")));
    }

    [Test]
    public async Task ThrowsAsync_NoException_ThrowsAsync()
    {
        var ex = await Assert.ThrowsAsync<AssertionFailedException>(
            () => Assert.ThrowsAsync<InvalidOperationException>(() => Task.CompletedTask));
        Assert.Contains("no exception was thrown", ex.Message);
    }

    [Test]
    public async Task ThrowsAsync_TwoArgStringOverload_TreatsStringAsCustomMessageAsync()
    {
        var ex = await Assert.ThrowsAsync<AssertionFailedException>(
            () => Assert.ThrowsAsync<InvalidOperationException>(
                () => Task.CompletedTask, "custom async failure"));
        Assert.Equal("custom async failure", ex.Message);
    }

    [Test]
    public void Throws_NullAction_ThrowsArgumentNull()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => Assert.Throws<InvalidOperationException>((Action)null!));
        Assert.Equal("action", ex.ParamName);
    }

    [Test]
    public async Task ThrowsAsync_NullAction_ThrowsArgumentNullAsync()
    {
        var ex = await Assert.ThrowsAsync<ArgumentNullException>(
            () => Assert.ThrowsAsync<InvalidOperationException>((Func<Task>)null!));
        Assert.Equal("action", ex.ParamName);
    }

    [Test]
    public async Task ThrowsAsync_ActionReturnsNullTask_ThrowsArgumentExceptionAsync()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => Assert.ThrowsAsync<InvalidOperationException>(() => null!));
        Assert.Contains("null Task", ex.Message);
        Assert.Equal("action", ex.ParamName);
    }

    [Test]
    public async Task ThrowsAsync_NullReturningActionExpectedExceptionType_StillReportsMisuseAsync()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => Assert.ThrowsAsync<ArgumentException>(() => null!));
        Assert.Contains("null Task", ex.Message);
    }

    [Test]
    public async Task Throws_ChecksTheParameterNameAsync()
    {
        static void Fail() => throw new ArgumentNullException("value");
        static Task FailAsync() => Task.FromException(new ArgumentNullException("value"));

        Assert.Equal("value", Assert.Throws<ArgumentException>("value", Fail).ParamName);
        Assert.Equal("value", Assert.ThrowsExactly<ArgumentNullException>("value", Fail).ParamName);
        await Assert.ThrowsAsync<ArgumentException>("value", FailAsync);
        await Assert.ThrowsExactlyAsync<ArgumentNullException>("value", FailAsync);

        var mismatch = Assert.Throws<AssertionFailedException>(() => Assert.Throws<ArgumentException>("other", Fail));
        Assert.Equal("Expected ArgumentException for parameter \"other\" but it names \"value\".", mismatch.Message);
        Assert.IsType<ArgumentNullException>(mismatch.InnerException);
        Assert.Throws<AssertionFailedException>(() => Assert.ThrowsExactly<ArgumentException>("value", Fail));
        await Assert.ThrowsAsync<AssertionFailedException>(() => Assert.ThrowsAsync<ArgumentException>("other", FailAsync));
        await Assert.ThrowsAsync<AssertionFailedException>(() => Assert.ThrowsExactlyAsync<ArgumentException>("value", FailAsync));
    }

    [Test]
    public async Task RecordException_ReturnsTheExceptionOrNullAsync()
    {
        Assert.Null(Assert.RecordException(static () => { }));
        Assert.IsType<FormatException>(Assert.RecordException(static () => throw new FormatException()));
        Assert.IsType<OperationCanceledException>(Assert.RecordException(static () => throw new OperationCanceledException()));

        Assert.Null(await Assert.RecordExceptionAsync(static () => Task.CompletedTask));
        Assert.IsType<FormatException>(await Assert.RecordExceptionAsync(static async () =>
        {
            await Task.Yield();
            throw new FormatException();
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => Assert.RecordExceptionAsync(static () => null!));
        Assert.Throws<TestSkippedException>(() => Assert.RecordException(static () => Assert.Skip("later")));
    }
}
