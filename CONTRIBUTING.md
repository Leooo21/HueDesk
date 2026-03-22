# Contributing

Thanks for your interest in contributing.

## Development setup

1. Use Windows 10/11 desktop session.
2. Install .NET 8 SDK.
3. Build project:

   dotnet build

4. Preview sort without moving icons:

   dotnet run -- sort --dry-run

## Pull request workflow

1. Fork and create a feature branch.
2. Keep changes focused and small.
3. Ensure build passes locally.
4. Describe behavior changes and test steps in the PR.

## Scope and style

- Keep desktop-shell interop changes minimal and verified.
- Avoid unrelated refactors in the same PR.
- Keep command-line behavior backward compatible unless discussed in an issue.
