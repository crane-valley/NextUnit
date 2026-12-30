using System.Collections.Immutable;
using System.Globalization;
using NextUnit.Generator.Builders;
using NextUnit.Generator.Formatters;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;
using NextUnit.Shared;

namespace NextUnit.Generator.Emitters;

// The VSTest adapter finds this type and its properties by name, so a rename breaks
// discovery at run time only.
internal static class RegistryEmitter
{
    public static string Emit(
        IReadOnlyList<EmittableTestMethod> tests,
        ImmutableArray<LifecycleMethodDescriptor> beforeLifecycle,
        ImmutableArray<LifecycleMethodDescriptor> afterLifecycle,
        int maxTestCasesPerMethod,
        (bool GenerateIndex, bool CompactRepeats) flags,
        bool usePlan)
    {
        var index = flags.GenerateIndex ? new TestIndexBuilder() : null;
        var lifecycleMethods = beforeLifecycle.Concat(afterLifecycle).ToList();
        var lifecycleByType = lifecycleMethods
            .GroupBy(l => l.FullyQualifiedTypeName)
            .ToDictionary(g => g.Key, g => g.ToList());
        var globalLifecycle = GlobalLifecycleMethods.Collect(lifecycleMethods);
        var partition = TestPartition.Create(tests);

        var writer = new CodeWriter();
        EmitFileHeader(writer);
        writer.Indent();
        EmitEmptyArrayFields(writer);

        var staticCases = GetStaticCases(partition, lifecycleByType);
        if (usePlan && partition.StaticCount != 0)
        {
            var plan = new TestPlanEmitter();
            foreach (var testCase in staticCases)
            {
                index?.Add('S', testCase.Test, testCase.Id);
                plan.Add(testCase);
            }

            plan.Emit(writer, partition.StaticCount);
        }
        else
        {
            var layout = new StaticCaseLayout(writer, partition.StaticCount, flags.CompactRepeats && partition.HasStaticRepeats);
            EmitStaticProperty(writer, layout, partition.StaticCount, () =>
            {
                foreach (var testCase in staticCases)
                {
                    index?.Add('S', testCase.Test, testCase.Id);
                    TestCaseEmitter.EmitStaticCases(writer, layout, testCase);
                }
            });
            layout.EmitFactories();
        }

        if (usePlan && partition.RuntimeTests.Count != 0)
        {
            EmitSourcePlan(writer, partition, lifecycleByType, index);
        }
        else
        {
            EmitSourceDescriptors(writer, partition, lifecycleByType, index);
        }

        EmitGlobalLifecycleProperty(writer, "GlobalBeforeAssemblyMethods", globalLifecycle.BeforeAssembly);
        EmitGlobalLifecycleProperty(writer, "GlobalAfterAssemblyMethods", globalLifecycle.AfterAssembly);
        EmitGlobalLifecycleProperty(writer, "GlobalBeforeSessionMethods", globalLifecycle.BeforeSession);
        EmitGlobalLifecycleProperty(writer, "GlobalAfterSessionMethods", globalLifecycle.AfterSession);
        EmitMaxTestCasesPerMethod(writer, maxTestCasesPerMethod);

        if (index is not null)
        {
            writer.WriteLine(index.GetDeclaration());
            writer.WriteLine();
        }

        EmitDynamicDependencies(writer, partition);
        EmitModuleInitializer(writer);
        EmitRegistryProvider(writer);

        writer.Unindent();
        writer.WriteLine("}");
        return writer.ToString();
    }

    private static void EmitSourcePlan(
        CodeWriter writer,
        TestPartition partition,
        Dictionary<string, List<LifecycleMethodDescriptor>> lifecycleByType,
        TestIndexBuilder? index)
    {
        var plan = new TestPlanEmitter("Source");
        AddToIndex('D', partition.TestDataTests);
        AddToIndex('C', partition.ClassDataSourceTests);
        AddToIndex('P', partition.CombinedDataSourceTests);
        foreach (var (record, test) in partition.RuntimeTests)
        {
            plan.AddSources(record, test, LifecycleMethodsFor(lifecycleByType, test));
        }

        plan.EmitSources(writer);

        EmitList("TestDataDescriptors", "TestDataDescriptor", "TestData");
        EmitList("ClassDataSourceDescriptors", "ClassDataSourceDescriptor", "ClassData");
        EmitList("CombinedDataSourceDescriptors", "CombinedDataSourceDescriptor", "Combined");

        void AddToIndex(char kind, List<TestMethodDescriptor> tests)
        {
            foreach (var test in tests)
            {
                index?.Add(kind, test, test.Id);
            }
        }

        void EmitList(string propertyName, string elementTypeName, string list)
        {
            writer.WriteLine($"public static global::System.Collections.Generic.IReadOnlyList<global::NextUnit.Internal.{elementTypeName}> {propertyName} => Sources.{list};");
            writer.WriteLine();
        }
    }

    private static void EmitSourceDescriptors(
        CodeWriter writer,
        TestPartition partition,
        Dictionary<string, List<LifecycleMethodDescriptor>> lifecycleByType,
        TestIndexBuilder? index)
    {
        EmitDescriptorArrayProperty(writer, "TestDataDescriptors", "global::NextUnit.Internal.TestDataDescriptor", () =>
        {
            foreach (var test in partition.TestDataTests)
            {
                index?.Add('D', test, test.Id);
                var methods = LifecycleMethodsFor(lifecycleByType, test);
                foreach (var dataSource in test.TestDataSources)
                {
                    TestCaseEmitter.EmitTestDataDescriptor(writer, test, methods, dataSource);
                }
            }
        });

        EmitDescriptorArrayProperty(writer, "ClassDataSourceDescriptors", "global::NextUnit.Internal.ClassDataSourceDescriptor", () =>
        {
            foreach (var test in partition.ClassDataSourceTests)
            {
                index?.Add('C', test, test.Id);
                TestCaseEmitter.EmitClassDataSourceDescriptor(
                    writer, test, LifecycleMethodsFor(lifecycleByType, test), test.ClassDataSources);
            }
        });

        EmitDescriptorArrayProperty(writer, "CombinedDataSourceDescriptors", "global::NextUnit.Internal.CombinedDataSourceDescriptor", () =>
        {
            foreach (var test in partition.CombinedDataSourceTests)
            {
                index?.Add('P', test, test.Id);
                TestCaseEmitter.EmitCombinedDataSourceDescriptor(
                    writer, test, LifecycleMethodsFor(lifecycleByType, test));
            }
        });
    }

    private static void EmitFileHeader(CodeWriter writer)
    {
        writer.WriteLine("// <auto-generated />");
        writer.WriteLine("#pragma warning disable");
        writer.WriteLine("#nullable enable");
        writer.WriteLine("using System;");
        writer.WriteLine("using System.Threading;");
        writer.WriteLine("using System.Threading.Tasks;");
        writer.WriteLine();
        writer.WriteLine("namespace NextUnit.Generated;");
        writer.WriteLine();
        writer.WriteLine("[global::System.CodeDom.Compiler.GeneratedCode(\"NextUnit.Generator\", \"1.0.0\")]");
        writer.WriteLine("internal static class GeneratedTestRegistry");
        writer.WriteLine("{");
    }

    private static void EmitEmptyArrayFields(CodeWriter writer)
    {
        writer.WriteLine("private static readonly global::NextUnit.Internal.LifecycleMethodDelegate[] EmptyLifecycleMethods = [];");
        writer.WriteLine("private static readonly string[] EmptyStrings = [];");
        writer.WriteLine("private static readonly global::System.Type[] EmptyTypes = [];");
        writer.WriteLine();
    }

    private static void EmitDescriptorArrayProperty(
        CodeWriter writer,
        string propertyName,
        string elementTypeName,
        Action emitElements)
    {
        writer.WriteLine($"public static global::System.Collections.Generic.IReadOnlyList<{elementTypeName}> {propertyName} {{ get; }} =");
        writer.Indent();
        writer.WriteLine($"new {elementTypeName}[]");
        writer.WriteLine("{");
        writer.Indent();
        emitElements();
        writer.Unindent();
        writer.WriteLine("};");
        writer.Unindent();
        writer.WriteLine();
    }

    private static void EmitStaticProperty(CodeWriter writer, StaticCaseLayout layout, long count, Action emitElements)
    {
        const string item = StaticCaseLayout.Item;
        if (!layout.Compact && !layout.Split)
        {
            EmitDescriptorArrayProperty(writer, "TestCases", item, emitElements);
            return;
        }

        writer.WriteLine($"public static global::System.Collections.Generic.IReadOnlyList<{item}> TestCases {{ get; }} = CreateTestCases();");
        writer.WriteLine();
        if (layout.Split)
        {
            emitElements();
            count = layout.FinishChunks();
        }

        writer.WriteLine($"private static {item}[] CreateTestCases()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"const int count = {count.ToString(CultureInfo.InvariantCulture)};");
        writer.WriteLine($"var cases = new {item}[count];");
        if (layout.Split)
        {
            layout.EmitCalls();
        }
        else
        {
            emitElements();
        }
        writer.WriteLine("return cases;");
        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();
    }

    private static IEnumerable<StaticCase> GetStaticCases(
        TestPartition partition,
        Dictionary<string, List<LifecycleMethodDescriptor>> lifecycleByType)
    {
        foreach (var test in partition.RegularTests)
        {
            var lifecycleMethods = LifecycleMethodsFor(lifecycleByType, test);
            if (test.ArgumentSets.IsDefaultOrEmpty)
            {
                yield return new(test, lifecycleMethods, test.Id, test.DisplayName, null);
                continue;
            }

            for (var i = 0; i < test.ArgumentSets.Length; i++)
            {
                var row = test.ArgumentSets[i];
                var name = DisplayNameFormatter.BuildParameterizedDisplayName(test.MethodName, test.CustomDisplayName, row.Values);
                yield return new(test, lifecycleMethods, row.GetBaseId(test.Id, i), name, row.Values);
            }
        }

        // TestCaseExpansionValidator already filtered these combinations to count them. Excluding them
        // again would repeat a pass that nothing bounds, and the two results could disagree.
        foreach (var emittable in partition.MatrixTests)
        {
            var test = emittable.Test;
            var lifecycleMethods = LifecycleMethodsFor(lifecycleByType, test);
            var combinations = emittable.MatrixCombinations;
            for (var i = 0; i < combinations.Length; i++)
            {
                var name = DisplayNameFormatter.BuildMatrixDisplayName(
                    test.MethodName, test.CustomDisplayName, test.MatrixParameters, combinations[i]);
                yield return new(test, lifecycleMethods, $"{test.Id}[M{i}]", name, combinations[i]);
            }
        }
    }

    private static void EmitGlobalLifecycleProperty(
        CodeWriter writer,
        string propertyName,
        List<LifecycleMethodDescriptor> methods)
    {
        writer.Write($"public static global::NextUnit.Internal.LifecycleMethodDelegate[] {propertyName} {{ get; }} = ");

        // NEXTUNIT015 already fails the build. Emitting the hook would bury it under a CS0122.
        methods = methods.Where(method => method.IsReachable).ToList();

        if (methods.Count == 0)
        {
            writer.WriteLine("EmptyLifecycleMethods;");
        }
        else
        {
            writer.WriteLine("new global::NextUnit.Internal.LifecycleMethodDelegate[]");
            writer.WriteLine("{");
            writer.Indent();
            foreach (var method in methods)
            {
                writer.WriteLine($"{CodeBuilder.BuildLifecycleMethodDelegate(method.InvocationTypeName, method.MethodName, method.IsStatic, method.ReturnKind, method.AcceptsCancellationToken)},");
            }

            writer.Unindent();
            writer.WriteLine("};");
        }

        writer.WriteLine();
    }

    // Always emitted: discovery reads a missing member as a registry that predates the cap.
    private static void EmitMaxTestCasesPerMethod(CodeWriter writer, int maxTestCasesPerMethod)
    {
        writer.WriteLine($"public static int MaxTestCasesPerMethod {{ get; }} = {maxTestCasesPerMethod.ToString(CultureInfo.InvariantCulture)};");
        writer.WriteLine();
    }

    // Read from the partition, not the raw descriptors: a shadowed data source yields no rows, and
    // naming it here would replace its NU0022 with a CS0122.
    private static void EmitDynamicDependencies(CodeWriter writer, TestPartition partition)
    {
        var expandedSourceTypes = partition.TestDataTests
            .SelectMany(test => test.TestDataSources.Select(source => source.MemberTypeName))
            .Concat(partition.ClassDataSourceTests
                .SelectMany(test => test.ClassDataSources.Select(source => source.TypeName)))
            .Concat(partition.CombinedDataSourceTests
                .SelectMany(test => test.CombinedParameterSources
                    .SelectMany(source => new[] { source.MemberTypeName, source.ClassTypeName })));

        var reflectionRootTypes = partition.AllTests
            .SelectMany(test => new[]
            {
                test.FullyQualifiedTypeName,
                test.DisplayNameFormatterType
            })
            .Concat(expandedSourceTypes)
            .Where(typeName => !string.IsNullOrWhiteSpace(typeName))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(typeName => typeName, StringComparer.Ordinal);

        foreach (var typeName in reflectionRootTypes)
        {
            writer.WriteLine($"[global::System.Diagnostics.CodeAnalysis.DynamicDependency(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All, typeof({typeName}))]");
        }
    }

    private static void EmitModuleInitializer(CodeWriter writer)
    {
        writer.WriteLine("[global::System.Runtime.CompilerServices.ModuleInitializer]");
        writer.WriteLine("internal static void RegisterWithTestHost()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("global::NextUnit.Internal.GeneratedTestRegistryStore.Register(new RegistryProvider());");
        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();
    }

    private static void EmitRegistryProvider(CodeWriter writer)
    {
        writer.WriteLine("private sealed class RegistryProvider : global::NextUnit.Internal.IGeneratedTestRegistry");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("public global::System.Collections.Generic.IReadOnlyList<global::NextUnit.Internal.TestCaseDescriptor> TestCases => GeneratedTestRegistry.TestCases;");
        writer.WriteLine("public global::System.Collections.Generic.IReadOnlyList<global::NextUnit.Internal.TestDataDescriptor> TestDataDescriptors => GeneratedTestRegistry.TestDataDescriptors;");
        writer.WriteLine("public global::System.Collections.Generic.IReadOnlyList<global::NextUnit.Internal.ClassDataSourceDescriptor> ClassDataSourceDescriptors => GeneratedTestRegistry.ClassDataSourceDescriptors;");
        writer.WriteLine("public global::System.Collections.Generic.IReadOnlyList<global::NextUnit.Internal.CombinedDataSourceDescriptor> CombinedDataSourceDescriptors => GeneratedTestRegistry.CombinedDataSourceDescriptors;");
        writer.WriteLine("public global::NextUnit.Internal.LifecycleMethodDelegate[] GlobalBeforeAssemblyMethods => GeneratedTestRegistry.GlobalBeforeAssemblyMethods;");
        writer.WriteLine("public global::NextUnit.Internal.LifecycleMethodDelegate[] GlobalAfterAssemblyMethods => GeneratedTestRegistry.GlobalAfterAssemblyMethods;");
        writer.WriteLine("public global::NextUnit.Internal.LifecycleMethodDelegate[] GlobalBeforeSessionMethods => GeneratedTestRegistry.GlobalBeforeSessionMethods;");
        writer.WriteLine("public global::NextUnit.Internal.LifecycleMethodDelegate[] GlobalAfterSessionMethods => GeneratedTestRegistry.GlobalAfterSessionMethods;");
        writer.WriteLine("public int MaxTestCasesPerMethod => GeneratedTestRegistry.MaxTestCasesPerMethod;");
        writer.Unindent();
        writer.WriteLine("}");
    }

    // The syntax providers see only this compilation, so hooks of a base class in another assembly
    // come with the descriptor.
    private static TestLifecycleMethods LifecycleMethodsFor(
        Dictionary<string, List<LifecycleMethodDescriptor>> lifecycleByType,
        TestMethodDescriptor test)
    {
        var declared = lifecycleByType.TryGetValue(test.FullyQualifiedTypeName, out var methods)
            ? methods
            : new List<LifecycleMethodDescriptor>();

        return TestLifecycleMethods.Create(test.InheritedLifecycleMethods, declared);
    }

    private sealed class TestPartition
    {
        public long StaticCount { get; private set; }
        public bool HasStaticRepeats { get; private set; }
        public List<TestMethodDescriptor> RegularTests { get; } = new();
        public List<EmittableTestMethod> MatrixTests { get; } = new();
        public List<TestMethodDescriptor> TestDataTests { get; } = new();
        public List<TestMethodDescriptor> ClassDataSourceTests { get; } = new();
        public List<TestMethodDescriptor> CombinedDataSourceTests { get; } = new();
        public List<(char Record, TestMethodDescriptor Test)> RuntimeTests { get; } = new();

        public IEnumerable<TestMethodDescriptor> AllTests =>
            RegularTests
                .Concat(MatrixTests.Select(static matrix => matrix.Test))
                .Concat(TestDataTests)
                .Concat(ClassDataSourceTests)
                .Concat(CombinedDataSourceTests);

        public static TestPartition Create(IReadOnlyList<EmittableTestMethod> tests)
        {
            var partition = new TestPartition();

            foreach (var emittable in tests)
            {
                var test = emittable.Test;

                var kind = TestExpansionClassifier.Classify(test);
                if (kind is TestExpansionKind.Regular or TestExpansionKind.Matrix)
                {
                    partition.StaticCount += emittable.ProjectedCount;
                    partition.HasStaticRepeats |= test.RepeatCount > 1 && emittable.ProjectedCount > 0;
                }

                switch (kind)
                {
                    case TestExpansionKind.CombinedDataSource:
                        partition.CombinedDataSourceTests.Add(test);
                        partition.RuntimeTests.Add((TestPlanText.Combined, test));
                        break;

                    case TestExpansionKind.ClassDataSource:
                        partition.ClassDataSourceTests.Add(test);
                        partition.RuntimeTests.Add((TestPlanText.ClassData, test));
                        break;

                    case TestExpansionKind.TestData:
                        partition.TestDataTests.Add(test);
                        partition.RuntimeTests.Add((TestPlanText.TestData, test));
                        break;

                    case TestExpansionKind.Matrix:
                        partition.MatrixTests.Add(emittable);
                        break;

                    default:
                        partition.RegularTests.Add(test);
                        break;
                }
            }

            return partition;
        }
    }

    private sealed class GlobalLifecycleMethods
    {
        public List<LifecycleMethodDescriptor> BeforeAssembly { get; } = new();
        public List<LifecycleMethodDescriptor> AfterAssembly { get; } = new();
        public List<LifecycleMethodDescriptor> BeforeSession { get; } = new();
        public List<LifecycleMethodDescriptor> AfterSession { get; } = new();

        public static GlobalLifecycleMethods Collect(List<LifecycleMethodDescriptor> lifecycleMethods)
        {
            var global = new GlobalLifecycleMethods();

            foreach (var method in lifecycleMethods)
            {
                if (!method.IsStatic)
                {
                    continue;
                }

                if (method.BeforeScopes.Contains(LifecycleScopeConstants.Assembly))
                {
                    global.BeforeAssembly.Add(method);
                }

                if (method.AfterScopes.Contains(LifecycleScopeConstants.Assembly))
                {
                    global.AfterAssembly.Add(method);
                }

                if (method.BeforeScopes.Contains(LifecycleScopeConstants.Session))
                {
                    global.BeforeSession.Add(method);
                }

                if (method.AfterScopes.Contains(LifecycleScopeConstants.Session))
                {
                    global.AfterSession.Add(method);
                }
            }

            return global;
        }
    }
}
