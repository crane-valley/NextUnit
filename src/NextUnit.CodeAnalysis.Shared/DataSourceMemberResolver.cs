using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

internal readonly struct ResolvedDataSourceMember
{
    public ResolvedDataSourceMember(
        ISymbol? symbol,
        ITypeSymbol? memberType,
        bool acceptsCancellationToken,
        DataSourceBindingIssue issue = DataSourceBindingIssue.None)
    {
        Symbol = symbol;
        MemberType = memberType;
        AcceptsCancellationToken = acceptsCancellationToken;
        Issue = issue;
    }

    public ISymbol? Symbol { get; }

    public ITypeSymbol? MemberType { get; }

    public bool AcceptsCancellationToken { get; }

    public DataSourceBindingIssue Issue { get; }
}

// The analyzers and the generator share this, or a diagnostic could describe an overload that is never emitted.
internal static class DataSourceMemberResolver
{
    public static ResolvedDataSourceMember Resolve(
        INamedTypeSymbol? typeSymbol,
        string memberName,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        if (typeSymbol is null)
        {
            return default;
        }

        var members = GetCandidateMembers(typeSymbol, memberName);
        var compilingAssembly = knownDataSourceTypes.CompilingAssembly;

        // This pass runs first, so a suite with both Rows() and Rows(CancellationToken) stays bound to Rows().
        foreach (var member in members)
        {
            if (!member.IsStatic)
            {
                continue;
            }

            // The emitted call has no type argument, so a generic overload cannot be bound.
            ITypeSymbol? memberType = member switch
            {
                IMethodSymbol { Parameters.Length: 0, Arity: 0 } method => method.ReturnType,
                IPropertySymbol property => property.Type,
                IFieldSymbol field => field.Type,
                _ => null
            };

            if (memberType is null)
            {
                continue;
            }

            // Skipping an unreachable member would silently bind a later overload with other data.
            if (!GeneratedRegistryAccess.CanReachMember(member, compilingAssembly))
            {
                return new ResolvedDataSourceMember(
                    member,
                    memberType,
                    false,
                    DataSourceBindingIssue.MemberNotAccessible);
            }

            return new ResolvedDataSourceMember(
                member,
                memberType,
                false,
                ClassifyShapeIssue(memberType, knownDataSourceTypes));
        }

        // Only an asynchronous source can pass a token on: the synchronous provider takes no arguments.
        foreach (var member in members)
        {
            if (member is not IMethodSymbol { IsStatic: true, Parameters.Length: 1, Arity: 0 } method ||
                !IsCancellationToken(method.Parameters[0]))
            {
                continue;
            }

            var classification = knownDataSourceTypes.Classify(method.ReturnType);

            if (!GeneratedRegistryAccess.CanReachMember(method, compilingAssembly))
            {
                if (classification.IsAsync ||
                    classification.Shape == DataSourceShape.UnsupportedAwaitable ||
                    knownDataSourceTypes.ImplementsAsyncEnumerable(method.ReturnType))
                {
                    return new ResolvedDataSourceMember(
                        method,
                        method.ReturnType,
                        false,
                        DataSourceBindingIssue.MemberNotAccessible);
                }

                continue;
            }

            if (classification.IsAsync)
            {
                return new ResolvedDataSourceMember(method, method.ReturnType, true);
            }

            // Returned unbound, so NU0014 can name the member.
            if (classification.Shape == DataSourceShape.UnsupportedAwaitable)
            {
                return new ResolvedDataSourceMember(
                    method,
                    method.ReturnType,
                    false,
                    DataSourceBindingIssue.UnsupportedAwaitable);
            }

            // Classify also reports Sync for a type it does not recognize, so the collection shape is tested instead.
            if (KnownDataSourceTypes.IsSyncCollection(method.ReturnType))
            {
                return new ResolvedDataSourceMember(
                    method,
                    method.ReturnType,
                    false,
                    DataSourceBindingIssue.CancellationTokenOnSynchronousSource);
            }
        }

        return default;
    }

    public static ImmutableArray<ISymbol> GetCandidateMembers(INamedTypeSymbol typeSymbol, string memberName)
    {
        for (var level = typeSymbol;
            level is not null && level.SpecialType != SpecialType.System_Object;
            level = level.BaseType)
        {
            var members = level.GetMembers(memberName);
            if (!members.IsEmpty)
            {
                return members;
            }
        }

        return ImmutableArray<ISymbol>.Empty;
    }

    private static DataSourceBindingIssue ClassifyShapeIssue(
        ITypeSymbol? memberType,
        KnownDataSourceTypes knownDataSourceTypes) =>
        knownDataSourceTypes.Classify(memberType).Shape == DataSourceShape.UnsupportedAwaitable
            ? DataSourceBindingIssue.UnsupportedAwaitable
            : DataSourceBindingIssue.None;

    public static INamedTypeSymbol? FindShadowedDeclaringType(
        INamedTypeSymbol typeSymbol,
        string memberName,
        KnownDataSourceTypes knownDataSourceTypes,
        bool isTestDataSource)
    {
        var foundNearest = false;

        for (var level = typeSymbol;
            level is not null && level.SpecialType != SpecialType.System_Object;
            level = level.BaseType)
        {
            if (level.GetMembers(memberName).IsEmpty)
            {
                continue;
            }

            if (!foundNearest)
            {
                foundNearest = true;
                continue;
            }

            if (WouldBindAt(level, memberName, knownDataSourceTypes, isTestDataSource))
            {
                return level;
            }
        }

        return null;
    }

    private static bool WouldBindAt(
        INamedTypeSymbol level,
        string memberName,
        KnownDataSourceTypes knownDataSourceTypes,
        bool isTestDataSource)
    {
        var resolved = Resolve(level, memberName, knownDataSourceTypes);

        if (resolved.Symbol is null || resolved.Issue != DataSourceBindingIssue.None)
        {
            return false;
        }

        return isTestDataSource ||
            resolved.Symbol is IMethodSymbol { Parameters.Length: 0 } or IPropertySymbol or IFieldSymbol;
    }

    // The token is emitted as a plain value, so a ref or out parameter would not compile.
    private static bool IsCancellationToken(IParameterSymbol parameter) =>
        parameter.RefKind == RefKind.None &&
        parameter.Type is INamedTypeSymbol
        {
            Name: "CancellationToken",
            ContainingNamespace:
            {
                Name: "Threading",
                ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
            }
        };
}
