# Compare inner arrays and lists by their elements

- Status: accepted
- Date: 2027-01-01

## Context and Problem Statement

`Assert.Equal` compares two sequences element by element, and it used `object.Equals` for each pair.
An inner array has no equality of its own, so two equal `int[][]` values failed. The message showed
`Expected System.Int32[], Actual System.Int32[]`. Moving a suite from xUnit, which looks into inner
sequences, needed workarounds such as comparing hex strings.

Which inner values should `Assert.Equal` look into?

## Considered Options

- Every inner `IEnumerable`, as xUnit does.
- Inner values that implement the non-generic `IList`: arrays, `List<T>`, immutable arrays and similar types.
- None, and tell users to compare the inner sequences themselves.

## Decision Outcome

Chosen option: inner values that implement `IList`, at any depth up to 32.

An assertion that passes although the values differ is worse than one that fails. Some sequences hold
more than their elements: two `GroupBy` groups can have the same elements and different keys. They do
not implement `IList`, so they keep their own equality.

- A pair that `object.Equals` accepts stays equal. The change can only turn a failure into a pass.
- Arrays with more than one dimension must also have the same lengths.
- The depth limit ends the comparison of lists that contain themselves. They count as different, as before.
- `NotEqual` and `NotSequenceEqual` stay as they are. Looking into inner sequences there would turn
  passing tests into failing ones, and `NU0025` already points to these calls.

### Consequences

- Good, because nested arrays need no workaround and the message points to the element that differs.
- Good, because the check needs no reflection, so it works the same under Native AOT.
- Bad, because inner sets, dictionaries and queries still need an explicit comparison.
- Bad, because a type that implements `IList` and defines stricter equality is compared by its elements.
  `Assert.Equal` already treats such a type that way when it is not nested.
