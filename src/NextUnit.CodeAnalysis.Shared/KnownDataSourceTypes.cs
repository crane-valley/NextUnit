using System.Text;
using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

internal readonly struct DataSourceClassification
{
    public DataSourceClassification(DataSourceShape shape, ITypeSymbol? rowType, bool rowTypeIsAmbiguous = false)
    {
        Shape = shape;
        RowType = rowType;
        RowTypeIsAmbiguous = rowTypeIsAmbiguous;
    }

    public DataSourceShape Shape { get; }

    public ITypeSymbol? RowType { get; }

    public bool RowTypeIsAmbiguous { get; }

    public bool IsAsync =>
        Shape == DataSourceShape.AsyncEnumerable ||
        Shape == DataSourceShape.TaskOfCollection ||
        Shape == DataSourceShape.ValueTaskOfCollection;
}

internal readonly struct KnownDataSourceTypes
{
    private readonly INamedTypeSymbol? _task;
    private readonly INamedTypeSymbol? _genericTask;
    private readonly INamedTypeSymbol? _valueTask;
    private readonly INamedTypeSymbol? _genericValueTask;
    private readonly INamedTypeSymbol? _asyncEnumerable;

    private KnownDataSourceTypes(
        INamedTypeSymbol? task,
        INamedTypeSymbol? genericTask,
        INamedTypeSymbol? valueTask,
        INamedTypeSymbol? genericValueTask,
        INamedTypeSymbol? asyncEnumerable,
        Compilation? compilation,
        SemanticModel? semanticModel)
    {
        _task = task;
        _genericTask = genericTask;
        _valueTask = valueTask;
        _genericValueTask = genericValueTask;
        _asyncEnumerable = asyncEnumerable;
        Compilation = compilation;
        SemanticModel = semanticModel;
    }

    public Compilation? Compilation { get; }

    public SemanticModel? SemanticModel { get; }

    public IAssemblySymbol? CompilingAssembly => Compilation?.Assembly;

    public static KnownDataSourceTypes Create(Compilation compilation) =>
        Create(compilation, semanticModel: null);

    public static KnownDataSourceTypes Create(SemanticModel semanticModel) =>
        Create(semanticModel.Compilation, semanticModel);

    private static KnownDataSourceTypes Create(Compilation compilation, SemanticModel? semanticModel) =>
        new(
            compilation.GetTypeByMetadataName(WellKnownTypeNames.Task),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.GenericTask),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.ValueTask),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.GenericValueTask),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.AsyncEnumerable),
            compilation,
            semanticModel);

    public bool ImplementsAsyncEnumerable(ITypeSymbol? type) =>
        type is INamedTypeSymbol namedType && TryGetAsyncElementType(namedType, out _) is not null;

    // Synchronous first: a type that implements both interfaces was expanded that way before async sources existed.
    public DataSourceClassification Classify(ITypeSymbol? memberType)
    {
        if (memberType is null)
        {
            return new DataSourceClassification(DataSourceShape.Sync, null);
        }

        if (IsSyncCollection(memberType))
        {
            return new DataSourceClassification(
                DataSourceShape.Sync,
                TryGetSyncElementType(memberType, out var syncIsAmbiguous),
                syncIsAmbiguous);
        }

        if (memberType is not INamedTypeSymbol namedType)
        {
            return new DataSourceClassification(DataSourceShape.Sync, null);
        }

        var asyncElementType = TryGetAsyncElementType(namedType, out var asyncIsAmbiguous);
        if (asyncElementType is not null)
        {
            return new DataSourceClassification(
                DataSourceShape.AsyncEnumerable,
                asyncElementType,
                asyncIsAmbiguous);
        }

        return ClassifyAwaitable(namedType);
    }

    // A type derived from Task<T> is still awaited as one, so the base chain is walked.
    private DataSourceClassification ClassifyAwaitable(INamedTypeSymbol namedType)
    {
        for (INamedTypeSymbol? current = namedType; current is not null; current = current.BaseType)
        {
            var isTask = Matches(current.OriginalDefinition, _genericTask);
            var isValueTask = Matches(current.OriginalDefinition, _genericValueTask);

            if (isTask || isValueTask)
            {
                var awaitedType = current.TypeArguments[0];
                if (!IsSyncCollection(awaitedType))
                {
                    return new DataSourceClassification(DataSourceShape.UnsupportedAwaitable, null);
                }

                return new DataSourceClassification(
                    isTask ? DataSourceShape.TaskOfCollection : DataSourceShape.ValueTaskOfCollection,
                    TryGetSyncElementType(awaitedType, out var isAmbiguous),
                    isAmbiguous);
            }

            if (Matches(current, _task) || Matches(current, _valueTask))
            {
                return new DataSourceClassification(DataSourceShape.UnsupportedAwaitable, null);
            }
        }

        return new DataSourceClassification(DataSourceShape.Sync, null);
    }

    private ITypeSymbol? TryGetAsyncElementType(INamedTypeSymbol namedType, out bool isAmbiguous)
    {
        isAmbiguous = false;

        if (_asyncEnumerable is null)
        {
            return null;
        }

        if (Matches(namedType.OriginalDefinition, _asyncEnumerable))
        {
            return namedType.TypeArguments[0];
        }

        ITypeSymbol? selected = null;
        foreach (var candidate in namedType.AllInterfaces)
        {
            if (Matches(candidate.OriginalDefinition, _asyncEnumerable))
            {
                isAmbiguous |= selected is not null;
                selected = SelectRowType(selected, candidate.TypeArguments[0]);
            }
        }

        return selected;
    }

    private static bool Matches(ISymbol candidate, INamedTypeSymbol? known) =>
        known is not null && SymbolEqualityComparer.Default.Equals(candidate, known);

    public static bool IsSyncCollection(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol)
        {
            return true;
        }

        if (type.SpecialType == SpecialType.System_Collections_IEnumerable)
        {
            return true;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (candidate.SpecialType == SpecialType.System_Collections_IEnumerable)
            {
                return true;
            }
        }

        return false;
    }

    public static ITypeSymbol? TryGetSyncElementType(ITypeSymbol? type, out bool isAmbiguous)
    {
        isAmbiguous = false;

        if (type is IArrayTypeSymbol array)
        {
            return array.ElementType;
        }

        if (type is not INamedTypeSymbol namedType)
        {
            return null;
        }

        if (IsGenericEnumerable(namedType))
        {
            return namedType.TypeArguments[0];
        }

        ITypeSymbol? selected = null;
        foreach (var candidate in namedType.AllInterfaces)
        {
            if (IsGenericEnumerable(candidate))
            {
                isAmbiguous |= selected is not null;
                selected = SelectRowType(selected, candidate.TypeArguments[0]);
            }
        }

        return selected;
    }

    public static bool IsTestDataRow(ITypeSymbol? type) =>
        type is INamedTypeSymbol
        {
            IsGenericType: true,
            MetadataName: NextUnitAttributeNames.MetadataNames.TestDataRow or NextUnitAttributeNames.MetadataNames.TestDataReference,
            ContainingNamespace:
            {
                Name: NextUnitAttributeNames.Namespace,
                ContainingNamespace.IsGlobalNamespace: true
            }
        };

    public static bool IsTestDataReference(ITypeSymbol? type) =>
        type?.MetadataName == NextUnitAttributeNames.MetadataNames.TestDataReference && IsTestDataRow(type);

    // AllInterfaces has no documented order, so ties are broken by name and then by assembly.
    private static ITypeSymbol SelectRowType(ITypeSymbol? selected, ITypeSymbol candidate)
    {
        if (selected is null)
        {
            return candidate;
        }

        var selectedIsRow = IsTestDataRow(selected);
        var candidateIsRow = IsTestDataRow(candidate);

        if (selectedIsRow != candidateIsRow)
        {
            return candidateIsRow ? candidate : selected;
        }

        var order = string.CompareOrdinal(
            candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            selected.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

        if (order == 0)
        {
            order = string.CompareOrdinal(AssemblyKey(candidate), AssemblyKey(selected));
        }

        return order < 0 ? candidate : selected;
    }

    // Two assemblies reached through extern aliases can hold the same qualified name, also inside a type argument.
    private static string AssemblyKey(ITypeSymbol type)
    {
        var builder = new StringBuilder();
        AppendAssemblyKey(type, builder);
        return builder.ToString();
    }

    private static void AppendAssemblyKey(ITypeSymbol type, StringBuilder builder)
    {
        if (type is IArrayTypeSymbol array)
        {
            AppendAssemblyKey(array.ElementType, builder);
            return;
        }

        if (type is INamedTypeSymbol namedType)
        {
            builder.Append(namedType.ContainingAssembly?.Identity.GetDisplayName());

            for (INamedTypeSymbol? current = namedType; current is not null; current = current.ContainingType)
            {
                foreach (var typeArgument in current.TypeArguments)
                {
                    AppendAssemblyKey(typeArgument, builder);
                }
            }
        }

        // A separator after every node, so that two different shapes cannot flatten to one key.
        builder.Append(';');
    }

    private static bool IsGenericEnumerable(INamedTypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T;
}
