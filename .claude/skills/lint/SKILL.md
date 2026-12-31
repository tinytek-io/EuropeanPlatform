---
name: lint
description: Lint code via the developer CLI - backend (.NET analyzers in the build), frontend (oxlint), and the developer CLI itself.
---

# Lint

```bash
dotnet run --project developer-cli -- lint [--backend] [--frontend] [--cli] [--self-contained-system <name>] [--no-build] --quiet
```

Use `developer-cli` exactly as written - do not expand to an absolute worktree path.

- `--backend` - .NET (builds the solution; compiler, code-style, and analyzer warnings are errors)
- `--frontend` - React/TypeScript (oxlint)
- `--cli` - the developer CLI itself (builds it with warnings as errors, into an output folder of its own)
- `--self-contained-system <name>` - narrows backend linting to one SCS (e.g. `account`, `main`)
- `--no-build` - skip backend and developer CLI linting, which a successful `build` of the same target has already done. Never after `build --no-analyzers`, which reports no findings

No arguments lints everything. Every finding fails CI regardless of severity - fix all of them.

## Backend findings come from the build

There is no separate backend inspection. The rules live in `.editorconfig` at the repository root and run in every build, so a successful `build --backend` without `--no-analyzers` means the backend has no findings, and `lint --backend --no-build` has nothing left to check. Most code-style findings are fixed by `format`, which does not need a successful build; fix the rest in the code. A rule is only turned off in `.editorconfig`, with a one-line reason - never with `#pragma`.

The developer CLI rebuilds itself with findings as warnings, so that a finding never stops it from starting. `build --cli` and `lint --cli` turn them into errors.

After `build` succeeds, run `format`, `lint`, `test` in parallel with `--no-build`. Frontend lint often needs code rewrites - run after each bigger change.

## Examples

```bash
dotnet run --project developer-cli -- lint --quiet                                                # everything
dotnet run --project developer-cli -- lint --frontend --quiet                                     # frontend
dotnet run --project developer-cli -- lint --backend --self-contained-system main --quiet         # one SCS
```

## Always pass --quiet

Verbose output goes to a log file. On success the CLI prints a single line; on failure it prints the first findings and the path of the log with the rest, and exits 1.
