---
name: test
description: Run backend (.NET) xUnit tests and frontend (Rstest) unit tests via the developer CLI.
---

# Test

```bash
dotnet run --project developer-cli -- test [--backend] [--frontend] [--self-contained-system <name>] [--filter <expr>] [--no-build] [--exclude-category <cat>] [--coverage] --quiet
```

Use `developer-cli` exactly as written - do not expand to an absolute worktree path.

- `--backend` - .NET (xUnit) tests only
- `--frontend` - frontend unit tests only (Rstest, run through each package's `test` script)
- `--self-contained-system <name>` - narrows to one SCS (e.g. `account`, `main`)
- `--filter <expr>` - forwarded to `dotnet test --filter` to scope to a subset of tests
- `--no-build` - skip rebuild before running (faster after a recent build)
- `--exclude-category <cat>` - defaults to `Noisy`; pass an empty string to include them
- `--coverage` - also measures the line coverage of each system and prints it. A run of every backend test fails when a system is below its minimum in `application/test-coverage.json`; a narrower run only prints its figures. CI runs this on every change, so leave it out of the normal loop

No arguments runs the frontend unit tests and every backend test across every SCS. An option that scopes backend tests (`--self-contained-system`, `--filter`, `--gateway`) runs backend tests only.

Frontend unit tests live in a package's `tests/` folder as `*.test.ts` and import their test API from `@rstest/core`. A package opts in with a `test` script (`rstest run`) and an `rstest.config.ts`; see `.claude/rules/frontend/unit-tests.md` for how to set a package up and write the tests.

After `build` succeeds, run `format`, `lint`, `test` in parallel with `--no-build`.

## Examples

```bash
dotnet run --project developer-cli -- test --quiet                                                # all tests
dotnet run --project developer-cli -- test --frontend --quiet                                     # frontend unit tests
dotnet run --project developer-cli -- test --self-contained-system account --quiet                # one SCS
dotnet run --project developer-cli -- test --filter "FullyQualifiedName~LoginTests" --quiet       # filter by name
dotnet run --project developer-cli -- test --no-build --quiet                                     # after a recent build
dotnet run --project developer-cli -- test --backend --coverage --quiet                           # backend tests with coverage
```

## Always pass --quiet

Verbose output goes to a log file. On success the CLI prints a one-line summary (totals + duration); on failure it lists the failed test names plus the log path - read the log if you need stack traces. Without `--quiet` every test result streams into the conversation.
