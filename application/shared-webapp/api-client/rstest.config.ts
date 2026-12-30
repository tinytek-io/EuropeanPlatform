import { libraryTestConfig } from "@repo/config/rstest/library.ts";
import { defineConfig } from "@rstest/core";

// The files left out of the measurement hold only types, which the compiler checks, or run as a command in a
// process of their own, which the tests start but coverage cannot see.
export default defineConfig({
  extends: libraryTestConfig,
  coverage: {
    include: ["client/**/*.ts", "generator/**/*.ts"],
    exclude: ["client/types.ts", "generator/openApiDocument.ts", "generator/contentMapper.ts"]
  }
});
