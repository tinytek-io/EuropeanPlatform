import { pluginTypeCheck } from "@rsbuild/plugin-type-check";
import { defineConfig } from "@rslib/core";

export default defineConfig({
  source: {
    entry: {
      index: ["./**/*.tsx", "./**/*.ts", "!*.config.ts", "!tests/**", "!generator/**", "!node_modules/**", "!dist/**"]
    }
  },
  lib: [
    {
      bundle: false,
      // The sources sit in one folder, so without this the JavaScript would be written to dist without it.
      outBase: ".",
      dts: true,
      format: "esm"
    }
  ],
  output: {
    target: "web"
  },
  plugins: [pluginTypeCheck()]
});
