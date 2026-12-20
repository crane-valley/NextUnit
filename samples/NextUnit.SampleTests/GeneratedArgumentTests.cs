using NextUnit.Core;

namespace NextUnit.SampleTests;

public sealed class GeneratedArgumentTests
{
    [Test]
    [Arguments(1)]
    public void Widen(long value) => Assert.Equal(1L, value);

    public void Widen(int value) => throw new InvalidOperationException("Invoked the helper overload.");

    [Test]
    public ValueTask MatrixWidenAsync([Matrix(1, 2)] long value, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Assert.True(value is 1 or 2);
        return ValueTask.CompletedTask;
    }

    public ValueTask MatrixWidenAsync(int value, CancellationToken token) =>
        throw new InvalidOperationException("Invoked the helper overload.");

    [Test]
    [Arguments((byte)1, typeof(byte))]
    [Arguments((sbyte)-1, typeof(sbyte))]
    [Arguments((short)-2, typeof(short))]
    [Arguments((ushort)3, typeof(ushort))]
    [Arguments(1u, typeof(uint))]
    public void BoxedArguments(object value, Type expectedType, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Assert.Equal(expectedType, value.GetType());
        Assert.Equal(expectedType, TestContext.Current!.Arguments![0]!.GetType());
    }

    [Test]
    [Arguments(1)]
    public void DynamicArgument(dynamic value) => Assert.Equal(1, (object)value);

    public void DynamicArgument(int value) => throw new InvalidOperationException("Invoked the helper overload.");

    [Test]
    [Arguments('\n')]
    [Arguments('\'')]
    [Arguments('\\')]
    public void CharacterLiterals(char value) => Assert.True(value is '\n' or '\'' or '\\');
}
