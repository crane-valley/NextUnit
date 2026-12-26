namespace NextUnit.Generator.Models;

internal enum KeyedDataSignature
{
    NotUsed,
    Valid,
    Invalid,
}

internal readonly record struct ArgumentSet
{
    public ArgumentSet(EquatableArray<ConstantValue> values, string? key = null)
    {
        Values = values;
        Key = key;
    }

    public EquatableArray<ConstantValue> Values { get; }
    public string? Key { get; }

    public string GetBaseId(string methodId, int position)
        => Key is null ? $"{methodId}[{position}]" : methodId + GetKeySuffix();

    public string GetKeySuffix() => $"[key-{Key}]";
}
