using System.Text;
using NextUnit.Generator.Builders;
using NextUnit.Generator.Formatters;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Emitters;

/// <summary>
/// Emits the descriptor initializers that make up the generated registry.
/// </summary>
/// <remarks>
/// The four descriptor kinds differ only in their leading identity and data-source properties;
/// everything from <c>Parallel</c> onwards is identical, so those blocks are emitted once here.
/// The emitted text is pinned byte-for-byte by the generator snapshot tests.
/// </remarks>
internal static class TestCaseEmitter
{
    public static void EmitStaticCases(
        CodeWriter writer,
        TestIndexBuilder? index,
        StaticCaseLayout layout,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods,
        string baseId,
        string baseDisplayName,
        EquatableArray<ConstantValue>? arguments)
    {
        index?.Add('S', test, baseId);

        // [Arguments()] has a real, empty row. Only a plain test has null arguments.
        var invocation = arguments.HasValue
            ? CodeBuilder.BuildParameterizedTestMethodDelegate(test.FullyQualifiedTypeName, test.MethodName,
                test.Parameters, arguments.Value, test.IsStatic, test.ReturnKind, test.AcceptsCancellationToken, test.HasOverloads)
            : CodeBuilder.BuildTestMethodDelegate(test.FullyQualifiedTypeName, test.MethodName,
                test.IsStatic, test.ReturnKind, test.AcceptsCancellationToken);
        var argumentLiteral = arguments.HasValue ? ArgumentFormatter.BuildArgumentsLiteral(arguments.Value) : null;

        var count = test.RepeatCount ?? 1;
        if (layout.Compact && count > 1)
        {
            var assignment = layout.BeginInitializer(count);
            writer.WriteLine($"for (var repeat = 0; repeat < {LiteralFormatter.Int(count)}; repeat++)");
            writer.WriteLine("{");
            writer.Indent();
            // Keep user text inside a quoted expression so braces and quotes cannot become code.
            const string create = "global::System.String.Create(global::System.Globalization.CultureInfo.InvariantCulture, $\"{";
            EmitDescriptor(
                create + AttributeHelper.ToLiteral(baseId) + "}#{repeat}\")",
                create + AttributeHelper.ToLiteral(baseDisplayName) + "} (Repeat #{repeat + 1})\")",
                "repeat", assignment);
            writer.Unindent();
            writer.WriteLine("}");
            return;
        }

        // Repeat(1) still has an indexed identity, unlike a method with no Repeat attribute.
        for (var i = 0; i < count; i++)
        {
            int? repeatIndex = test.RepeatCount.HasValue ? i : null;
            var id = repeatIndex.HasValue ? $"{baseId}#{i}" : baseId;
            var displayName = repeatIndex.HasValue ? $"{baseDisplayName} (Repeat #{i + 1})" : baseDisplayName;
            EmitDescriptor(AttributeHelper.ToLiteral(id), AttributeHelper.ToLiteral(displayName),
                repeatIndex.HasValue ? LiteralFormatter.Int(i) : null, layout.BeginInitializer(1));
        }

        void EmitDescriptor(string id, string displayName, string? repeatIndex, string? assignment)
        {
            if (assignment is not null)
            {
                writer.Write(assignment);
            }

            BeginDescriptor(writer, layout.Split ? null : "TestCaseDescriptor");
            writer.WriteLine(layout.Split ? $"Id = new({id})," : $"Id = new global::NextUnit.Internal.TestCaseId({id}),");
            writer.WriteLine($"DisplayName = {displayName},");
            EmitTestClassBlock(writer, test, lifecycleMethods, layout);
            writer.WriteLine($"TestMethod = {invocation},");
            EmitLifecycleAndParallelBlock(writer, test, lifecycleMethods, layout);
            EmitDependencyAndSkipBlock(writer, test);
            if (argumentLiteral is not null)
            {
                writer.WriteLine($"Arguments = {argumentLiteral},");
            }

            if (test.HasKeyedData)
            {
                writer.WriteLine("IsKeyedRow = true,");
            }

            EmitLabelBlock(writer, test);
            if (repeatIndex is not null)
            {
                writer.WriteLine($"RepeatIndex = {repeatIndex},");
            }

            EmitRetryBlock(writer, test);
            EmitCultureBlock(writer, test);
            EmitDisplayNameAndPriorityBlock(writer, test);
            EndDescriptor(writer, assignment: assignment is not null);
        }
    }

    /// <summary>
    /// Emits a test data descriptor for tests using [TestData].
    /// </summary>
    public static void EmitTestDataDescriptor(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods,
        TestDataSource dataSource)
    {
        var dataSourceType = dataSource.MemberTypeName ?? test.FullyQualifiedTypeName;

        // The type the attribute points at names the descriptor, and the type that declares the
        // resolved member qualifies the call. They are the same except for an inherited source, and
        // keeping them apart is deliberate: DataSourceType builds the row id prefix, so binding the
        // call correctly must not move a single test case id. The fallback covers an unbound member,
        // which emits no access at all, and the two cases the call gives up on qualifying: a
        // declaring type whose name the generated file cannot bind, and one whose name spells a type
        // retired as an error, which is a CS0619 the file's blanket pragma cannot suppress.
        var accessType = dataSource.DeclaringTypeName ?? dataSourceType;

        BeginDescriptor(writer, "TestDataDescriptor");
        EmitRuntimeDescriptorHeader(writer, test, lifecycleMethods);
        writer.WriteLine($"DataSourceName = {AttributeHelper.ToLiteral(dataSource.MemberName)},");
        writer.WriteLine($"DataSourceType = typeof({dataSourceType}),");
        var dataSourceProvider = dataSource.UnreachableMemberTypeName is { } unreachableTypeName
            ? CodeBuilder.BuildUnreachableDataSourceProvider(unreachableTypeName, dataSource.MemberName)
            : CodeBuilder.BuildTestDataSourceProvider(
                accessType,
                dataSource.MemberName,
                dataSource.MemberKind,
                dataSource.Shape,
                dataSource.RowTypeName);
        writer.WriteLine($"DataSourceProvider = {dataSourceProvider},");

        // Emitted only for an asynchronous source. The descriptor property already defaults to
        // null, so writing it for every synchronous source would be pure noise in the generated
        // file and would churn every existing snapshot baseline.
        var asyncDataSourceProvider = CodeBuilder.BuildAsyncTestDataSourceProvider(
            accessType,
            dataSource.MemberName,
            dataSource.MemberKind,
            dataSource.Shape,
            dataSource.RowTypeName,
            dataSource.AcceptsCancellationToken);
        if (asyncDataSourceProvider is not null)
        {
            writer.WriteLine($"AsyncDataSourceProvider = {asyncDataSourceProvider},");
        }

        // Emitted only when opted in, for the same reason as the asynchronous provider above: the
        // descriptor property already defaults to false, and writing it unconditionally would churn
        // every existing snapshot baseline for no gain.
        if (dataSource.DeferredEnumeration)
        {
            writer.WriteLine("DeferredEnumeration = true,");
        }

        EmitRuntimeRepeatCount(writer, test);
        writer.WriteLine($"ParameterTypes = {CodeBuilder.BuildParameterTypesLiteral(test.Parameters)},");
        EmitLifecycleAndParallelBlock(writer, test, lifecycleMethods);
        EmitDependencyAndSkipBlock(writer, test);
        EmitLabelBlock(writer, test);
        EmitRetryBlock(writer, test);
        EmitCultureBlock(writer, test);
        EmitDisplayNameAndPriorityBlock(writer, test);
        EndDescriptor(writer);
    }

    /// <summary>
    /// Emits a class data source descriptor for tests using [ClassDataSource&lt;T&gt;].
    /// </summary>
    public static void EmitClassDataSourceDescriptor(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods,
        EquatableArray<ClassDataSource> classDataSources)
    {
        var typesList = string.Join(", ", classDataSources.Select(s => $"typeof({s.TypeName})"));
        var dataSourceTypesLiteral = $"new global::System.Type[] {{ {typesList} }}";
        var factoriesList = string.Join(", ", classDataSources.Select(s => CodeBuilder.BuildDataSourceFactory(s.TypeName)));
        var dataSourceFactoriesLiteral = $"new global::NextUnit.Internal.DataSourceProviderDelegate[] {{ {factoriesList} }}";

        // Use the first data source's shared type and key (all should be the same from one attribute)
        var firstSource = classDataSources[0];

        BeginDescriptor(writer, "ClassDataSourceDescriptor");
        EmitRuntimeDescriptorHeader(writer, test, lifecycleMethods);
        writer.WriteLine($"DataSourceTypes = {dataSourceTypesLiteral},");
        writer.WriteLine($"DataSourceFactories = {dataSourceFactoriesLiteral},");

        // Emitted only when some source in this attribute offers more than one row type, for the
        // same reason the asynchronous provider is emitted only for an asynchronous source: the
        // descriptor property already defaults to empty, and writing it unconditionally would churn
        // every existing snapshot baseline for no gain. The array stays aligned with
        // DataSourceTypes when it is written, so a source with nothing to choose carries null.
        var rowReaders = classDataSources.Select(s => CodeBuilder.BuildClassDataSourceRowReader(s.RowTypeName)).ToArray();
        if (Array.Exists(rowReaders, reader => reader is not null))
        {
            var rowReadersList = string.Join(", ", rowReaders.Select(reader => reader ?? "null"));
            writer.WriteLine(
                "DataSourceRowReaders = new global::NextUnit.Internal.DataSourceRowReaderDelegate?[] " +
                $"{{ {rowReadersList} }},");
        }
        writer.WriteLine($"SharedType = {BuildSharedTypeLiteral(firstSource.SharedType)},");
        writer.WriteLine($"SharedKey = {LiteralFormatter.NullableString(firstSource.Key)},");
        EmitRuntimeRepeatCount(writer, test);
        writer.WriteLine($"ParameterTypes = {CodeBuilder.BuildParameterTypesLiteral(test.Parameters)},");
        EmitLifecycleAndParallelBlock(writer, test, lifecycleMethods);
        EmitDependencyAndSkipBlock(writer, test);
        EmitLabelBlock(writer, test);
        EmitRetryBlock(writer, test);
        EmitCultureBlock(writer, test);
        EmitDisplayNameAndPriorityBlock(writer, test);
        EndDescriptor(writer);
    }

    /// <summary>
    /// Emits a combined data source descriptor for tests using parameter-level data source attributes.
    /// </summary>
    public static void EmitCombinedDataSourceDescriptor(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods)
    {
        BeginDescriptor(writer, "CombinedDataSourceDescriptor");
        EmitRuntimeDescriptorHeader(writer, test, lifecycleMethods);
        writer.WriteLine($"ParameterSources = {BuildParameterSourcesLiteral(test)},");
        writer.WriteLine($"ParameterTypes = {CodeBuilder.BuildParameterTypesLiteral(test.Parameters)},");

        EmitRuntimeRepeatCount(writer, test);
        EmitLifecycleAndParallelBlock(writer, test, lifecycleMethods);
        EmitDependencyAndSkipBlock(writer, test);
        EmitLabelBlock(writer, test);
        EmitRetryBlock(writer, test);
        EmitCultureBlock(writer, test);
        EmitDisplayNameAndPriorityBlock(writer, test);
        EndDescriptor(writer);
    }

    /// <summary>
    /// Emits the <c>[Repeat]</c> count a runtime-expanded descriptor carries, and nothing when the
    /// test method declares none.
    /// </summary>
    /// <remarks>
    /// The two compile-time buckets expand <c>[Repeat]</c> here, by emitting one test case per
    /// iteration. The three runtime-expanded descriptors cannot: a combined method's parameter
    /// sources, a <c>[TestData]</c> member, and a <c>[ClassDataSource]</c> type all have a length
    /// that is knowable only once the host runs them, so the count rides on the descriptor and its
    /// expander multiplies by it at discovery.
    /// <para>
    /// Written only when the attribute is present, for the same reason as
    /// <c>AsyncDataSourceProvider</c> and <c>DeferredEnumeration</c>: the descriptor property already
    /// defaults to null, so emitting it unconditionally would churn every existing snapshot baseline
    /// for no gain.
    /// </para>
    /// </remarks>
    private static void EmitRuntimeRepeatCount(CodeWriter writer, TestMethodDescriptor test)
    {
        if (test.RepeatCount is { } repeatCount)
        {
            writer.WriteLine($"RepeatCount = {LiteralFormatter.Int(repeatCount)},");
        }
    }

    private static void BeginDescriptor(CodeWriter writer, string? descriptorTypeName)
    {
        writer.WriteLine(descriptorTypeName is null ? "new()" : $"new global::NextUnit.Internal.{descriptorTypeName}");
        writer.WriteLine("{");
        writer.Indent();
    }

    private static void EndDescriptor(CodeWriter writer, bool assignment = false)
    {
        writer.Unindent();
        writer.WriteLine(assignment ? "};" : "},");
    }

    /// <summary>
    /// Emits the identity and invocation properties shared by the three runtime-expanded descriptors.
    /// </summary>
    private static void EmitRuntimeDescriptorHeader(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods)
    {
        writer.WriteLine($"BaseId = {AttributeHelper.ToLiteral(test.Id)},");
        writer.WriteLine($"DisplayName = {AttributeHelper.ToLiteral(test.DisplayName)},");
        EmitTestClassBlock(writer, test, lifecycleMethods);
        writer.WriteLine($"TestMethodWithArguments = {CodeBuilder.BuildRuntimeParameterizedTestMethodDelegate(test)},");
    }

    private static void EmitTestClassBlock(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods,
        StaticCaseLayout? layout = null)
    {
        writer.WriteLine($"TestClass = typeof({test.FullyQualifiedTypeName}),");
        writer.WriteLine($"MethodName = {AttributeHelper.ToLiteral(test.MethodName)},");
        if (test.MetadataIndex is { } index)
        {
            writer.WriteLine($"MethodMetadata = GeneratedTestMetadata.Method{index},");
        }
        var factory = BuildTestClassFactory(test, lifecycleMethods);
        writer.WriteLine($"TestClassFactory = {layout?.Factory(factory) ?? factory},");
    }

    private static void EmitLifecycleAndParallelBlock(
        CodeWriter writer,
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods,
        StaticCaseLayout? layout = null)
    {
        // The core descriptors already carry the empty defaults. Repeating the initializers
        // in every row increases both Roslyn's input and the JIT work to start a test app.
        LifecycleEmitter.EmitLifecycleInfo(writer, test, lifecycleMethods, layout);

        if (!test.NotInParallel && test.ConstraintKeys.IsDefaultOrEmpty
            && test.ParallelGroup is null && test.ParallelLimit is null)
        {
            return;
        }

        writer.WriteLine("Parallel = new global::NextUnit.Internal.ParallelInfo");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"NotInParallel = {LiteralFormatter.Bool(test.NotInParallel)},");
        writer.WriteLine($"ConstraintKeys = {CodeBuilder.BuildStringArrayLiteral(test.ConstraintKeys)},");
        writer.WriteLine($"ParallelGroup = {LiteralFormatter.NullableString(test.ParallelGroup)},");
        writer.WriteLine($"ParallelLimit = {LiteralFormatter.NullableInt(test.ParallelLimit)}");
        writer.Unindent();
        writer.WriteLine("},");
    }

    private static void EmitDependencyAndSkipBlock(CodeWriter writer, TestMethodDescriptor test)
    {
        if (!test.Dependencies.IsDefaultOrEmpty)
        {
            writer.WriteLine($"Dependencies = {CodeBuilder.BuildDependenciesLiteral(test.Dependencies)},");
        }

        if (!test.DependencyInfos.IsDefaultOrEmpty)
        {
            writer.WriteLine($"DependencyInfos = {CodeBuilder.BuildDependencyInfosLiteral(test.DependencyInfos)},");
        }

        if (test.IsSkipped || test.SkipReason is not null)
        {
            writer.WriteLine($"IsSkipped = {LiteralFormatter.Bool(test.IsSkipped)},");
            writer.WriteLine($"SkipReason = {LiteralFormatter.NullableString(test.SkipReason)},");
        }

        if (test.IsExplicit || test.ExplicitReason is not null)
        {
            writer.WriteLine($"IsExplicit = {LiteralFormatter.Bool(test.IsExplicit)},");
            writer.WriteLine($"ExplicitReason = {LiteralFormatter.NullableString(test.ExplicitReason)},");
        }
    }

    private static void EmitLabelBlock(CodeWriter writer, TestMethodDescriptor test)
    {
        if (!test.Categories.IsDefaultOrEmpty)
        {
            writer.WriteLine($"Categories = {CodeBuilder.BuildStringArrayLiteral(test.Categories)},");
        }

        if (!test.Tags.IsDefaultOrEmpty)
        {
            writer.WriteLine($"Tags = {CodeBuilder.BuildStringArrayLiteral(test.Tags)},");
        }

        if (test.RequiresTestOutput)
        {
            writer.WriteLine("RequiresTestOutput = true,");
        }

        if (test.RequiresTestContext)
        {
            writer.WriteLine("RequiresTestContext = true,");
        }

        if (test.TimeoutMs.HasValue)
        {
            writer.WriteLine($"TimeoutMs = {LiteralFormatter.NullableInt(test.TimeoutMs)},");
        }
    }

    private static void EmitRetryBlock(CodeWriter writer, TestMethodDescriptor test)
    {
        if (test.RetryCount is null && test.RetryDelayMs == 0 && string.IsNullOrEmpty(test.RetryPolicyTypeName)
            && !test.IsFlaky && test.FlakyReason is null)
        {
            return;
        }

        writer.WriteLine("Retry = new global::NextUnit.Internal.RetryInfo");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"Count = {LiteralFormatter.NullableInt(test.RetryCount)},");
        writer.WriteLine($"DelayMs = {LiteralFormatter.Int(test.RetryDelayMs)},");

        // Emitted only when [Retry<TPolicy>] supplies a policy, for the same reason as the
        // asynchronous data source provider: the descriptor property already defaults to null, and
        // writing it for every test would churn every existing snapshot baseline for no gain. The
        // constructor call is direct, so nothing on this path reflects over the policy type.
        if (!string.IsNullOrEmpty(test.RetryPolicyTypeName))
        {
            writer.WriteLine($"PolicyFactory = static () => new {test.RetryPolicyTypeName}(),");
        }

        writer.WriteLine($"IsFlaky = {LiteralFormatter.Bool(test.IsFlaky)},");
        writer.WriteLine($"FlakyReason = {LiteralFormatter.NullableString(test.FlakyReason)}");
        writer.Unindent();
        writer.WriteLine("},");
    }

    /// <summary>
    /// Emits the declared cultures, and nothing at all when none are declared.
    /// </summary>
    /// <remarks>
    /// Conditional for the same reason as <c>PolicyFactory</c> above: the descriptor property
    /// already defaults to the shared empty instance, so emitting it for every test would churn
    /// every existing snapshot baseline without changing behavior.
    /// </remarks>
    private static void EmitCultureBlock(CodeWriter writer, TestMethodDescriptor test)
    {
        if (test.CultureName is null && test.UICultureName is null)
        {
            return;
        }

        writer.WriteLine("Culture = new global::NextUnit.Internal.TestCultureInfo");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"CultureName = {LiteralFormatter.NullableString(test.CultureName)},");
        writer.WriteLine($"UICultureName = {LiteralFormatter.NullableString(test.UICultureName)}");
        writer.Unindent();
        writer.WriteLine("},");
    }

    private static void EmitDisplayNameAndPriorityBlock(CodeWriter writer, TestMethodDescriptor test)
    {
        if (test.CustomDisplayName is not null)
        {
            writer.WriteLine($"CustomDisplayNameTemplate = {LiteralFormatter.NullableString(test.CustomDisplayName)},");
        }

        if (test.DisplayNameFormatterType is not null)
        {
            writer.WriteLine($"DisplayNameFormatterType = {LiteralFormatter.NullableTypeof(test.DisplayNameFormatterType)},");
        }

        if (test.Priority != 0)
        {
            writer.WriteLine($"Priority = {LiteralFormatter.Int(test.Priority)},");
        }
    }

    private static string BuildSharedTypeLiteral(int sharedType) => sharedType switch
    {
        SharedTypeConstants.None => "global::NextUnit.SharedType.None",
        SharedTypeConstants.Keyed => "global::NextUnit.SharedType.Keyed",
        SharedTypeConstants.PerClass => "global::NextUnit.SharedType.PerClass",
        SharedTypeConstants.PerAssembly => "global::NextUnit.SharedType.PerAssembly",
        SharedTypeConstants.PerSession => "global::NextUnit.SharedType.PerSession",
        _ => "global::NextUnit.SharedType.None"
    };

    private static string BuildParameterSourcesLiteral(TestMethodDescriptor test)
    {
        if (test.CombinedParameterSources.IsDefaultOrEmpty)
        {
            return "global::System.Array.Empty<global::NextUnit.Internal.ParameterDataSource>()";
        }

        var sb = new StringBuilder();
        sb.Append("new global::NextUnit.Internal.ParameterDataSource[] { ");

        for (var i = 0; i < test.CombinedParameterSources.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            var source = test.CombinedParameterSources[i];
            sb.Append(BuildParameterSourceLiteral(source, test.FullyQualifiedTypeName));
        }

        sb.Append(" }");
        return sb.ToString();
    }

    private static string BuildTestClassFactory(
        TestMethodDescriptor test,
        TestLifecycleMethods lifecycleMethods)
    {
        var requiresInstance = !test.IsStatic ||
            lifecycleMethods.BaseToDerived.Any(static lifecycle =>
                !lifecycle.IsStatic &&
                (lifecycle.BeforeScopes.Contains(LifecycleScopeConstants.Test) ||
                 lifecycle.AfterScopes.Contains(LifecycleScopeConstants.Test)));

        return CodeBuilder.BuildTestClassFactory(
            test.FullyQualifiedTypeName,
            test.ConstructorKind,
            requiresInstance);
    }

    private static string BuildParameterSourceLiteral(ParameterDataSourceDescriptor source, string testClassName)
    {
        var sb = new StringBuilder();
        sb.Append("new global::NextUnit.Internal.ParameterDataSource { ");
        sb.Append($"ParameterIndex = {LiteralFormatter.Int(source.ParameterIndex)}, ");
        sb.Append($"ParameterName = {AttributeHelper.ToLiteral(source.ParameterName)}, ");
        sb.Append($"Kind = global::NextUnit.Internal.ParameterDataSourceKind.{source.Kind}, ");

        switch (source.Kind)
        {
            case ParameterDataSourceKind.Inline:
                sb.Append($"InlineValues = {ArgumentFormatter.BuildArgumentsLiteral(source.InlineValues)}, ");
                sb.Append("MemberName = null, ");
                sb.Append("MemberType = null, ");
                sb.Append("MemberProvider = null, ");
                sb.Append("ClassDataSourceType = null, ");
                sb.Append("ClassDataSourceFactory = null, ");
                sb.Append("SharedType = global::NextUnit.SharedType.None, ");
                sb.Append("SharedKey = null");
                break;

            case ParameterDataSourceKind.Member:
                sb.Append("InlineValues = null, ");
                sb.Append($"MemberName = {AttributeHelper.ToLiteral(source.MemberName!)}, ");
                var memberType = source.MemberTypeName ?? testClassName;
                sb.Append($"MemberType = typeof({memberType}), ");

                // Split for the same reason as the [TestData] access above: MemberType is what the
                // runtime reflection fallback searches from, and the declaring type is what makes
                // the emitted call bind the member this generator resolved.
                var memberProvider = source.UnreachableMemberTypeName is { } unreachableMemberType
                    ? CodeBuilder.BuildUnreachableDataSourceProvider(unreachableMemberType, source.MemberName!)
                    : CodeBuilder.BuildDataSourceProvider(source.DeclaringTypeName ?? memberType, source.MemberName!, source.MemberKind);
                sb.Append($"MemberProvider = {memberProvider}, ");
                sb.Append("ClassDataSourceType = null, ");
                sb.Append("ClassDataSourceFactory = null, ");
                sb.Append("SharedType = global::NextUnit.SharedType.None, ");
                sb.Append("SharedKey = null");
                break;

            case ParameterDataSourceKind.Class:
                sb.Append("InlineValues = null, ");
                sb.Append("MemberName = null, ");
                sb.Append("MemberType = null, ");
                sb.Append("MemberProvider = null, ");
                sb.Append($"ClassDataSourceType = typeof({source.ClassTypeName}), ");
                sb.Append($"ClassDataSourceFactory = {CodeBuilder.BuildDataSourceFactory(source.ClassTypeName!)}, ");
                sb.Append($"SharedType = {BuildSharedTypeLiteral(source.SharedType)}, ");
                sb.Append($"SharedKey = {LiteralFormatter.NullableString(source.SharedKey)}");
                break;
        }

        sb.Append(" }");
        return sb.ToString();
    }
}
