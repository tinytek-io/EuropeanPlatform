import { defineConfig } from "@rstest/core";

// The package is plain TypeScript without a DOM, so the tests run in Node.
export default defineConfig({
  include: ["tests/**/*.test.ts"],
  unstubGlobals: true,
  // Other packages build on this one, so its coverage must not slip. The threshold is a floor to raise over time.
  // The files left out hold only types, which the compiler checks, or run as a command in a process of their own,
  // which the tests start but coverage cannot see.
  coverage: {
    enabled: true,
    provider: "v8",
    include: ["client/**/*.ts", "generator/**/*.ts"],
    exclude: ["client/types.ts", "generator/openApiDocument.ts", "generator/cli.ts"],
    reporters: ["text"],
    thresholds: { statements: 80, branches: 80, functions: 80, lines: 80 }
  }
});
