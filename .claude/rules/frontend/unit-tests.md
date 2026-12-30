---
paths: application/shared-webapp/*/tests/**,application/shared-webapp/*/rstest.config.ts,application/shared-webapp/config/rstest/*.ts
description: Rules for writing frontend unit tests with Rstest in the shared packages
---

# Unit Tests

Guidelines for unit testing the shared frontend packages under `application/shared-webapp/`. The self-contained systems build on these packages, so their logic is covered by unit tests and a coverage minimum. Rstest is the only test runner; user-facing behavior of the WebApps is covered by [end-to-end tests](/.claude/rules/end-to-end-tests/end-to-end-tests.md), not unit tests.

## Implementation

1. Set a package up for unit tests in exactly this way:
   - Put the tests in the package's `tests/` folder as `<subject>.test.ts`; shared test helpers go in `tests/fixture.ts`
   - Add the script `"test": "rstest run"` and `@repo/config` as a `devDependency` in the package's `package.json`
   - Add an `rstest.config.ts` that extends `libraryTestConfig` from `@repo/config/rstest/library.ts`; the shared settings (test discovery, coverage provider, coverage minimum) live there and are never repeated in a package
   - Exclude `tests/**` and `*.config.ts` from the package's `rslib.config.ts` entry so tests are not built into `dist`
   - See [api-client](/application/shared-webapp/api-client) for the reference setup

2. Declare what coverage measures in the package's `rstest.config.ts`:
   - List the source folders in `coverage.include`, so a file without any test counts as uncovered
   - Use `coverage.exclude` only for files that hold nothing but types, or that run in a process of their own where coverage cannot see them, and say why in a comment
   - Never lower the shared minimum in a package, and never exclude a file to reach it; write the missing test

3. Run tests with the **test** skill (`--frontend --quiet`); never call `rstest` directly. The run prints the coverage table to the log and fails below the minimum, locally and in CI

4. Write tests against the public behavior of the package:
   - Import `test`, `expect` and `rs` from `@rstest/core`; globals are off
   - Name each test as a full sentence stating the behavior, e.g. `"a query throws the error of a failed answer"`
   - Keep tests flat; use `describe` only when one file covers clearly separate subjects
   - Test one behavior per test, and cover the error cases as well as the happy path
   - Use `await expect(promise).resolves` / `.rejects` instead of `try`/`catch`
   - Never commit `test.only` or `test.skip`

5. Replace only the outer boundary, never the code under test:
   - Use `rs.fn()` for a function handed to the subject, and `rs.stubGlobal("fetch", ...)` for the network; stubbed globals are restored after every test by the shared config
   - Do not use `rs.mock()` to replace modules of the package itself; pass the dependency in, as `buildQueryOptions(calls, ...)` does
   - Start a real process only for code that is a process by nature, as the content mapper tests do

6. Test types together with behavior. A test file is type checked, so a call that must not compile is asserted with `// @ts-expect-error` followed by a comment stating why

7. Test React components with React Testing Library, and nothing else:
   - Render the component, find elements the way a user does (by role and accessible name), act on them, and assert what the user sees
   - Do not use Rstest Browser Mode, snapshot tests, or tests of a component's internal state
   - The shared setup for component tests (DOM environment, React build plugin, matchers) belongs in `@repo/config/rstest` next to `library.ts`. It is not there yet; until it is, do not add a DOM environment or Testing Library to a package on your own
   - Code that needs no DOM stays in Node: a hook is tested by rendering it on the server with `react-dom/server`, as [queryHooks.test.ts](/application/shared-webapp/api-client/tests/queryHooks.test.ts) does

## Examples

### Example 1 - Package Configuration

```ts
// ✅ DO: extend the shared settings and declare only what this package measures
import { libraryTestConfig } from "@repo/config/rstest/library.ts";
import { defineConfig } from "@rstest/core";

// The files left out hold only types, which the compiler checks.
export default defineConfig({
  extends: libraryTestConfig,
  coverage: {
    include: ["client/**/*.ts"],
    exclude: ["client/types.ts"]
  }
});

// ❌ DON'T: repeat or weaken the shared settings in a package
export default defineConfig({
  include: ["**/*.spec.ts"], // ❌ Tests are tests/**/*.test.ts
  globals: true, // ❌ Import the test API explicitly
  coverage: { provider: "istanbul", thresholds: { lines: 50 } } // ❌ Provider and minimum are shared
});
```

### Example 2 - A Test

```ts
import { expect, rs, test } from "@rstest/core";

import { type ApiCalls, buildQueryOptions } from "../client/queryOptions";
import { json } from "./fixture";

// ✅ DO: sentence name, dependency passed in, one behavior, promise asserted with rejects
test("a query throws the error of a failed answer", async () => {
  const call = rs.fn(async () => ({ error: { title: "Bad request" }, response: json({}, 400) }));
  const calls: ApiCalls = { GET: call };
  const signal = new AbortController().signal;

  await expect(buildQueryOptions(calls, "get", "/users").queryFn({ signal })).rejects.toEqual({ title: "Bad request" });
});

// ❌ DON'T: vague name, module mock of the package's own code, try/catch that passes when nothing throws
rs.mock("../client/fetchClient");
test("error", async () => {
  try {
    await buildQueryOptions(calls, "get", "/users").queryFn({ signal });
  } catch (error) {
    expect(error).toBeDefined();
  }
});
```
