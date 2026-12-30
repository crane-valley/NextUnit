# Store static tests as a data plan

- Status: accepted
- Date: 2026-12-30

## Context and Problem Statement

The generator used to emit one C# object initializer and one or more lambdas for every static test
case. The source, the compiled assembly and the startup work all grew with the number
of cases, although most of that code only carried text and settings. A new setting needed
its own C# emission code, and text from user attributes was written into executable source.

How can static tests be registered with less generated code while the public API, test IDs, display
names, trimming and Native AOT support stay the same?

## Decision Drivers

- One place should define how a setting travels from the generator to the runtime.
- Startup and build cost should not grow with a block of C# for each case.
- Text from attributes should be handled as data.
- Calls into user code must stay typed, so the trimmer sees them and no reflection is needed.
- `NextUnit.Generator` declares no package dependency on `NextUnit.Core`, so the versions can differ.

## Considered Options

- Keep one initializer per case and split large registries into smaller methods.
- Store the settings as data and emit only typed calls as C#.
- Store everything as data and call the tests through reflection.

## Decision Outcome

Chosen option: store the settings as data and emit only typed calls as C#.

This applies to plain tests and to tests with `[Arguments]`, `[KeyedData]` or `[Matrix]`.
[ADR 0003](0003-runtime-source-plan.md) covers tests with runtime data sources.

The generator writes one UTF-8 literal. `GeneratedTestPlan.ReadCases` in `NextUnit.Core` turns it into
the same `TestCaseDescriptor` objects as before. For each test class the generator also writes a class
derived from `GeneratedTestClass`, which holds the constructor call, the test calls, the argument
arrays, the hooks and any retry policy or formatter type.

### Plan format

The first line is the format version. Every other line is one record with cells separated by tabs.

- `C`, ID prefix: starts a class. The reader creates the next `GeneratedTestClass`.
- `T`, metadata index, method name, settings: a plain test.
- `M`, metadata index, method name, settings: a method whose argument rows follow.
- `R`, ID suffix, display name: one row of the method above it.

A setting is a name, or a name and a value joined by `=`. Only values that differ from the default are
written. Calls and methods are numbered from zero in plan order for each `C` record. The reader
expands `Repeat`, so a repeat count never changes the size of the plan. A class holds at most 128
calls. A longer class or method continues in a new `C` record.

Method signatures and source locations use a second plan with a shared string table:

- `S`, text: adds one string to the table.
- `M`, arity, line, file index, return type index, parameter type indexes: one method.

A backslash followed by four hexadecimal digits replaces backslashes, control characters, U+2028,
U+2029 and lone surrogates. `TestPlanText` holds the names and this rule. Both projects compile that
file, so the writer and the reader use one definition.

### Consequences

- Good, because the source and the assembly shrink. With 1,400 plain and argument cases the registry
  source went from 749 to 352 KB and the test assembly from 588 to 234 KB. With 1,400 matrix cases they
  went from 810 to 404 KB and from 460 to 178 KB.
- Good, because registration no longer needs the JIT to compile an initializer for every case. It took
  about 70 percent less time for 1,400 cases of either kind.
- Good, because names, reasons, categories and tags from attributes are now data. Only argument values
  are still written as C# literals.
- Good, because moving a test in its file changes only the method plan, not the registry.
- Bad, because each case now allocates its own delegate. Registering 1,400 plain and argument cases
  allocates 890 KB instead of 621 KB, and 1,400 matrix cases 913 KB instead of 592 KB.
- Bad, because the plan format is a contract between two packages. A reader that finds an unknown
  version, record or setting stops with a message that asks for matching releases and a rebuild.
- Bad, because the generator keeps the old emission for a project whose `NextUnit.Core` is too old to
  contain `GeneratedTestPlan`. `NextUnitCompactRepeats` has an effect only there.

### Rules for later changes

- Adding a setting needs a name in `TestPlanText`, one line in `TestPlanEmitter` and one case in the reader.
- Change `TestPlanText.Version` when an existing record or setting changes its meaning.
- Do not put values that must bind to user code, such as arguments or types, into the plan.
