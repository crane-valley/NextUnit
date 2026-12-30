namespace NextUnit.Generator.Models;

// A TypedConstant roots the compilation through its type symbol, so models must not hold one.
internal sealed record ConstantValue
{
    public ConstantValue(
        string codeLiteral,
        string displayLiteral,
        string equalityKey,
        bool isNull)
    {
        CodeLiteral = codeLiteral;
        DisplayLiteral = displayLiteral;
        EqualityKey = equalityKey;
        IsNull = isNull;
    }

    public string CodeLiteral { get; }

    public string DisplayLiteral { get; }

    public string EqualityKey { get; }

    public bool IsNull { get; }
}

internal sealed record ParameterDescriptor
{
    public ParameterDescriptor(
        string name,
        string typeofName,
        string fullyQualifiedTypeName,
        bool isValueType)
    {
        Name = name;
        TypeofName = typeofName;
        FullyQualifiedTypeName = fullyQualifiedTypeName;
        IsValueType = isValueType;
    }

    public string Name { get; }

    public string TypeofName { get; }

    public string FullyQualifiedTypeName { get; }

    public bool IsValueType { get; }
}
