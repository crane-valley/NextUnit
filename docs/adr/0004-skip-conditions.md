# Evaluate skip conditions at the start of the run

- Status: accepted
- Date: 2027-01-01

## Context and Problem Statement

`[Skip]` takes a fixed reason, and `Assert.SkipUnless` decides inside a running test. A suite whose
tests need a certain operating system, permission or service had to repeat the same call in every test
body, after the constructor and the hooks had already run. Other frameworks have attributes for this.
When should NextUnit evaluate such a condition, and how does it get from the attribute to the engine?

## Considered Options

- Evaluate during discovery and report the test as statically skipped.
- Evaluate in the engine when the test is about to start.
- Evaluate in the engine once, before it does anything else.

Instead of a base class, an attribute could name a static member, as `SkipUnless` does in xUnit v3.

## Decision Outcome

Chosen option: evaluate in the engine once, before it does anything else.

`SkipConditionAttribute` is an abstract class with one method, `GetSkipReason()`. The generator emits
the constructor call of the attribute as typed code, so nothing needs reflection. A test whose condition
gives a reason then goes through the engine like a test with `[Skip]`.

- Discovery stays free of user code that depends on the machine. `--list-tests` and the test index give
  the same result everywhere.
- Rows of one method share the condition, so it runs once for each method. The engine identifies the
  method by its metadata, because its rows can span several generated classes.
- A skipped test never reads a deferred data source and does not cause class setup. When conditions leave
  no test to run, assembly hooks do not run either. A run with only `[Skip]` tests still runs them, because
  that behavior is older and existing suites can rely on it.
- A condition that throws gives an error for each of its tests, and no data is read for them. Skipping
  them would hide a broken check. The engine reports them and takes them out before it plans the run, so a
  skipped dependency or a failed assembly setup cannot hide the error either.
- Conditions add up over the method, overridden methods, the class and its base classes. A test that
  needs Windows and a database must not run because a nearer attribute replaced one of the two.

A base class was chosen over a member name because it can take arguments, can be shared between projects
and gives the condition a name where it is used.

### Consequences

- Good, because a condition is written once and can cover a whole class.
- Bad, because a test index cannot show that a test will be skipped on this machine.
- Bad, because a replay batch notices the skip only during the run. It fails there, as for `Assert.Skip`.
- Bad, because conditions run one after another. A slow one delays the whole run.
