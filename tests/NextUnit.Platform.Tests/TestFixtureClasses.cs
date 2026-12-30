namespace NextUnit.Platform.Tests;

internal sealed class SampleTestClass
{
}

internal sealed class SecondSampleTestClass
{
}

internal sealed class ThrowingDisposeClass : IDisposable
{
    public void Dispose() => throw new InvalidOperationException("dispose boom");
}

internal sealed class ThrowingAsyncDisposeClass : IAsyncDisposable
{
    public ValueTask DisposeAsync() => throw new InvalidOperationException("async dispose boom");
}
