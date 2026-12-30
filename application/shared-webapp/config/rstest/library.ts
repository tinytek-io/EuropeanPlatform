import type { RstestConfig } from "@rstest/core";

// What every shared package tests with: tests in a `tests` folder, run in Node, with coverage measured through V8
// and a minimum the test run fails below. Other packages build on the shared ones, so their coverage must not slip.
// The minimum is a floor to raise over time. A package extends this and says which of its files to measure.
export const libraryTestConfig: RstestConfig = {
  include: ["tests/**/*.test.ts"],
  unstubGlobals: true,
  coverage: {
    enabled: true,
    provider: "v8",
    reporters: ["text"],
    thresholds: { statements: 80, branches: 80, functions: 80, lines: 80 }
  }
};
