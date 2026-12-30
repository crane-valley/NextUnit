# Store tests with runtime data sources as a data plan

- Status: accepted
- Date: 2026-12-30

## Context and Problem Statement

[ADR 0001](0001-static-test-plan.md) moved static tests into a data plan and left tests with
`[TestData]`, `[ClassDataSource]` or parameter sources such as `[ValuesFromMember]` on C# object
initializers. Those descriptors are emitted once per method, not once per row, so the expected gain
was small.

Measurements showed the opposite. A descriptor of this kind carries more C# than a static case: the
call with argument conversion, the source access, the types and, for parameter sources, one initializer
per parameter. With 1,400 methods, registration took about 290 ms. In paired runs that was about 16
times as long as for 1,400 plain tests from the plan. Should these tests move into the plan too?

## Considered Options

- Keep the C# descriptors.
- Store the settings in a second plan and emit only typed code as C#.

## Decision Outcome

Chosen option: store the settings in a second plan and emit only typed code as C#.

`GeneratedTestPlan.ReadSources` turns the plan into the same `TestDataDescriptor`,
`ClassDataSourceDescriptor` and `CombinedDataSourceDescriptor` objects as before. The plan is separate
from the one for static tests, because `ReadCases` returns only static cases. Classes and settings use
the records and names of ADR 0001. No existing record changed its meaning, so the version stays 1.

Each class derives from `GeneratedTestClass`, which now also holds the source access, the
asynchronous source access, the row readers and the source types. The registry passes one array with
every distinct list of parameter types.

### Plan format

- `D`, parameter types index, metadata index, method name, settings: a method with `[TestData]`.
- `K`, the same cells: a method with `[ClassDataSource]`.
- `P`, the same cells: a method whose parameters have sources.
- `F`, source number, source settings: one source of the method above it.

A `D` method gives one descriptor for each source. The other two give one descriptor with all sources.
A source number points to the typed code in the class. Methods that read the same source share a number.

### Measurements

Generated suites with 14 methods per class and two rows per source, on Windows x64. Times are
medians of 9 alternating runs, and changes are medians of the paired changes. "Mixed" has the three
kinds in equal parts.

- Registration of 1,400 `[TestData]` methods: 205.1 to 19.7 ms, -90%.
- Registration of 1,400 `[ClassDataSource]` methods: 318.9 to 30.3 ms, -91%.
- Registration of 1,400 methods with parameter sources: 445.5 to 49.5 ms, -89%.
- Registration of 1,400 mixed methods: 292.0 to 45.0 ms, -83%.
- Registration of 1,400 mixed methods with several settings each: 466.2 to 85.5 ms, -82%.
- Registration of 140 mixed methods: 29.2 to 21.5 ms, -31%. An earlier series showed -8%.
- Test assembly with 1,400 mixed methods: 966 to 391 KB, -60%.
- Registry source with 1,400 mixed methods: 1,971 to 794 KB, -60%.
- Allocations at registration of 1,400 mixed methods: 1,244 to 1,897 KB, +53%. With several settings
  each: 1,381 to 2,743 KB, +99%.
- Native AOT executable with 1,400 mixed methods: 15.96 to 14.55 MB, -9%.
- Native AOT registration of 1,400 mixed methods: 2.0 to 2.6 ms, +27%.

With 1,400 mixed methods, a full run used 36 percent less processor time and running one test used 41
percent less. With 140 methods neither showed a clear change, nor did a full run with Native AOT.

Other programs were running, so compare the paired changes and not the times of different suites.

### Consequences

- Good, because large suites start much faster, and assemblies and generated source shrink.
- Good, because text from attributes is now data for every kind of test.
- Good, because one reader handles the settings of every kind of test.
- Bad, because registration allocates about half as much again, and about twice as much when every
  method has several settings.
- Bad, because Native AOT gains only size. Its registration takes about 0.6 ms longer for 1,400 methods.
- Bad, because the generator keeps the C# descriptors for a `NextUnit.Core` without `GeneratedTestPlan`.
  `SourcePlanTests` compares both forms property by property.

### Rules for later changes

- A new setting for all tests follows ADR 0001. Copy it to the three descriptors in `GeneratedTestPlan` too.
- A new source setting needs a name in `TestPlanText`, one line in `TestPlanEmitter.AddSources` and one case
  in `ReadSource`.
