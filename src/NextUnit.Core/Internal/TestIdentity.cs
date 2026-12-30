namespace NextUnit.Internal;

internal enum SelectionKind
{
    Test,
    KeyedRow,
    Position,
    DeferredGroup,
    Unavailable
}

internal readonly struct TestIdentity(TestCaseDescriptor test)
{
    public string Uid { get; } = test.Id.Value;
    public string? DeferredGroupUid { get; } = test.DeferredGroupUid;
    public SelectionKind Classification { get; } = Classify(test);

    private static SelectionKind Classify(TestCaseDescriptor test)
    {
        if (test.DeferredGroupUid is not null || test.DeferredDataSource is not null)
        {
            return SelectionKind.DeferredGroup;
        }

        if (test.TestMethod is null && test.TestMethodWithArguments is null)
        {
            return SelectionKind.Unavailable;
        }

        if (test.IsKeyedRow)
        {
            return SelectionKind.KeyedRow;
        }

        return test.Arguments is null && test.TestMethodWithArguments is null
            ? SelectionKind.Test
            : SelectionKind.Position;
    }
}
