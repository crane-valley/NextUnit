# Do not let C# comments grow

- Status: accepted
- Date: 2026-12-30

## Context and Problem Statement

At version 4.2.0, 16 percent of all C# lines were comment lines. Most of them repeated the code,
described the design or explained ordinary code, so the few that matter were hard to find. A written
rule against such comments already existed and did not stop them.

One cause was the build. `CS1591` is an error in Release builds, so every new public member needed an
XML comment, even in `NextUnit.Internal`, which only generated code uses.

How can the repository keep useful comments and stop the others from coming back?

## Considered Options

- Rely on the written rule and on review.
- Limit the length of a comment, or the share of comments in a file.
- Stop requiring comments, and fail a pull request that raises the number of comment lines.

## Decision Outcome

Chosen option: stop requiring comments, and fail a pull request that raises the number of comment lines.
The comments that broke the rule were removed from all C# files at the same time.

A comment may only say why code differs from the standard implementation, where nobody could tell
without it. Design background belongs in `docs/adr`.

The public API is the exception. It may have XML comments, because IntelliSense shows them to users.
Public means what a test project can call. It does not include `NextUnit.Internal`, the generator or
the analyzers.

- `Directory.Build.props` turns `CS1591` off for every project.
- `.github/scripts/check-comment-budget.cs` compares the C# files that changed with the base commit and
  fails when the total number of comment lines went up. The PR Validation workflow runs it. XML comments
  on the public API are not counted. The script uses Roslyn, because telling the public API and strings
  from comments needs a C# parser. There is no exception token: a change that needs another comment
  removes an old one that breaks the rule.

### Consequences

- Good, because the number of counted comment lines can only stay the same or go down.
- Good, because the check needs no stored number and no list of exceptions.
- Bad, because the check counts lines and cannot judge them. Review still decides which ones stay.
- Bad, because nothing requires a description, so a new public API can ship without IntelliSense text.
