import { defineConfig } from "@rstest/core";

// The package is plain TypeScript without a DOM, so the tests run in Node.
export default defineConfig({
  include: ["tests/**/*.test.ts"],
  unstubGlobals: true
});
