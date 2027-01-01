# Compare the shape of arrays

- Status: accepted
- Date: 2027-01-01

## Context and Problem Statement

`Assert.Equal` compared a multi-dimensional array by enumerating it. An `int[2, 3]` was equal to an
`int[3, 2]`, an `int[1, 2, 3]` and an `int[6]` with the same elements in the same order, and an empty
`int[0, 3]` was equal to an empty `int[3, 0]`. A transposed or reshaped result could pass unnoticed.

The same values were compared with other libraries on 2027-01-01:

- xUnit 2.9.3, xUnit v3 4.0.4, NUnit 5.1.0 and AwesomeAssertions 9.6.0 tell all of these shapes apart.
- `ShouldBe` in Shouldly 4.3.0, `CollectionAssert.AreEqual` in MSTest 4.5.3 and `IsEquivalentTo` in
  TUnit 1.96.0 do not.

Should the shape be part of equality?

## Considered Options

- Compare the shape of any two arrays.
- Compare the shape only when both arrays have more than one dimension.
- Keep comparing the elements only, and document it.

## Decision Outcome

Chosen option: compare the shape of any two arrays. An assertion that passes although the values differ
is worse than one that fails.

- If either array has more than one dimension, the number of dimensions and every length must match.
- Two one-dimensional arrays with different lengths keep the message that lists the missing or extra elements.
- An array and another sequence, such as a `List<T>`, are still compared by their elements at the top level.
- A difference inside an array with more than one dimension is reported with one index per dimension.

### Consequences

- Good, because a transposed or reshaped array no longer passes.
- Good, because tests moved from xUnit or NUnit keep their meaning.
- Bad, because a test that compared a multi-dimensional array with a flat one now fails. It needs
  `Cast<T>()` on both sides. This is a break under trigger 2 in `docs/RELEASE_PROCESS.md`.

### Release

The owner decided on 2027-01-01 to ship this in 4.4.0 instead of waiting for a major version. No public
repository outside the owner's accounts was found to use NextUnit, and no multi-dimensional arrays were
found in the tests of the owner's projects that use it. NuGet downloads cannot show who uses a package,
so the upgrade note marks the change as breaking.
