# Run keyed serial tests next to other tests

- Status: accepted
- Date: 2027-01-01

## Context and Problem Statement

`[NotInParallel("key")]` is documented to serialize only the tests that share a key. The scheduler gave
each set of linked keys its own serial batch, and batches run one after another. So nothing else ran
during a keyed test, and two unrelated keys excluded each other.

This matters most for suites from xUnit and MSTest, where the tests of a class run one at a time and
classes run together. A key for each such class is the natural translation, and it turned the suite into
one long queue.

## Considered Options

- Keep the batches and document that a key only groups tests.
- Let workers take a lock for each key before a test.
- Put each set of linked keys into the parallel batch as one unit of work.

## Decision Outcome

Chosen option: put each set of linked keys into the parallel batch as one unit of work.

A worker takes the whole sequence and runs its tests in order of priority. Locks would block workers
that wait for a key, or need a scheduler that looks for another test, and several keys at once could
deadlock without a fixed order.

- Tests are linked when they share a key, also through a third test. A linked sequence can therefore
  serialize two tests that share no key themselves.
- A sequence runs in the batch of its smallest `[ParallelLimit]`.
- Among units of the same priority, sequences start first, because they take longer than one test.
- Tests without a key keep their own serial batch and run alone. Suites use this for measurements that
  other work would disturb.

### Consequences

- Good, because the behavior matches the documentation and keyed suites finish earlier.
- Bad, because a suite can have relied on a keyed test running alone. It has to drop the key.
- Bad, because one very long sequence still decides how long the batch takes.
