namespace NextUnit.CodeAnalysis.Shared;

internal enum DataSourceBindingIssue
{
    None,

    MemberNotAccessible,

    CancellationTokenOnSynchronousSource,

    UnsupportedAwaitable
}
