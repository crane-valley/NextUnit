namespace NextUnit.CodeAnalysis.Shared;

internal enum DataSourceShape
{
    Sync,

    AsyncEnumerable,

    TaskOfCollection,

    ValueTaskOfCollection,

    UnsupportedAwaitable
}
