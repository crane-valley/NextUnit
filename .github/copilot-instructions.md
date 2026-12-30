# GitHub Copilot Instructions (Short Version)

## Language Rules

- All **source code comments** must be **English**.
- Add a comment only to say **why** code differs from the standard implementation, where nobody could
  tell without it. Nothing else gets a comment, except that the public API may have XML documentation.

## Environment & Versions

- .NET 10 development **requires Visual Studio 2026**.
  Copilot must not reference "Visual Studio 2025" or other incorrect versions.
- When generating year/date strings:
  - If MCP or system context provides the current date → use it.
  - If not available → assume **January 2026**.
- Do not auto-insert copyright headers such as
  "Copyright (c) 2024 …" unless explicitly requested.

## Code Style & Formatting

- Prefer readable and robust code.
- Match existing naming conventions and project style.
- Always assume that code should be formatted with
  `dotnet format`:
  - Suggest running `dotnet format` after significant edits.
  - Code snippets should already follow typical `dotnet format` conventions.

## Project Management

- **When adding a new .csproj file**, always update the `NextUnit.slnx`
  file to include the new project.
  - Add the project path in the appropriate folder
    (e.g., `/sample/`, `/test/`, `/benchmark/`).
  - Ensure the solution file is valid XML and follows the existing structure.

## Interaction Rules

- Code blocks → language only.
- Avoid unnecessary dependencies or boilerplate.

## Conflict Resolution

- If these instructions conflict with explicit commands from the user
  or with clear project conventions, **follow the explicit instruction first**.
