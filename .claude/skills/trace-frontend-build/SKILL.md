---
name: trace-frontend-build
description: Find out where a frontend build spends its time, or where it stops, by tracing the Rsbuild or Rslib build of one package and summarizing the compiler phases, plugins, loaders and modules.
---

# Trace a Frontend Build

Every frontend package is built by Rspack, through Rsbuild (the three WebApps) or Rslib (the shared libraries). Rspack can write a trace of everything it does. Use this when a frontend build is slow or dies without a useful error. Measure first; do not change build configuration on a guess.

## STEP 1: Capture a Trace of One Package

Trace one package at a time. Run from the repository root:

```bash
RSPACK_PROFILE=TRACE RSPACK_TRACE_LAYER=logger RSPACK_TRACE_OUTPUT="$PWD/.workspace/frontend-trace/trace.json" \
  application/node_modules/.bin/turbo run build --cwd application --filter=<package> --only --force --env-mode=loose
```

`<package>` is the name in the package's `package.json`: `main-webapp`, `account-webapp`, `back-office-webapp`, `@repo/ui`, `@repo/infrastructure`, `@repo/utils`, `@repo/api-client`, `@repo/build` or `@repo/emails`.

Every flag is needed:

- `--only` builds the package without the packages it depends on. Each build writes to the same trace file, so without it the trace holds whichever build finished last. Build everything once with the **build** skill first, so the dependencies are there.
- `--force` skips the Turbo cache. A cached build runs no compiler and writes no trace.
- `--env-mode=loose` lets the `RSPACK_*` variables through to the build. Turbo drops them otherwise.
- `RSPACK_TRACE_LAYER=logger` writes one JSON object per line, which the summary script reads.

This is the one place where Turbo is called directly. Everything else goes through the developer CLI.

## STEP 2: If the Build Died, Read the End of the Trace

The last spans name the phase, plugin or loader that was running when the build stopped:

```bash
tail -n 20 .workspace/frontend-trace/trace.json
```

## STEP 3: Summarize Where the Time Went

```bash
node .claude/skills/trace-frontend-build/scripts/analyzeTrace.ts .workspace/frontend-trace/trace.json
```

The script prints four tables, slowest first: compiler phases, plugins, loaders and modules. Spans nest, so the rows of one table overlap: `Compiler:build` contains `Compilation:build_module_graph`, which contains every `NormalModule:run_loaders`. Compare rows; never add them up.

## STEP 4: Read the Result

| Where the time is | What it means | Where to look |
| :--- | :--- | :--- |
| `Compilation:build_module_graph`, `NormalModule:run_loaders` | Reading and transforming source files | The loaders table, then the modules table |
| `loader:builtin-swc` | Compiling TypeScript and React, including the Lingui macro plugin | Number of modules; a library that should be consumed from `dist` being compiled from source |
| `postcss-loader`, `loader:lightningcss` | Tailwind and CSS | `TailwindPlugin` in `application/shared-webapp/build/plugin` |
| `hook:CompilationProcessAssets`, `SwcJsMinimizerRspackPlugin` | Minifying the output; production builds only | Bundle size, not configuration |
| `hook:CompilationOptimizeDependencies`, `FlagDependencyUsagePlugin` | Tree shaking; grows with the number of modules | Number of modules |
| A plugin from `@repo/build` | One of the repository's own build plugins | Its source in `application/shared-webapp/build/plugin` |

Type checking is not in the trace. `pluginTypeCheck()` runs the TypeScript compiler in a process of its own, next to the build.

## STEP 5: Report and Clean Up

Report the slowest rows with their times, and what they point to. Change build configuration only when the trace shows the cause, and trace again afterwards to confirm the gain. The build setup is described in [build-system](/.claude/rules/frontend/build-system.md).

Delete `.workspace/frontend-trace` when done. A trace is tens of megabytes.
