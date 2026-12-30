namespace NextUnit.ReleaseVerify;

internal sealed class ReleaseVerifyException : Exception
{
    internal ReleaseVerifyException()
    {
    }

    internal ReleaseVerifyException(string message)
        : base(message)
    {
    }

    internal ReleaseVerifyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
