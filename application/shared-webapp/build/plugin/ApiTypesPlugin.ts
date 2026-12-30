import type { RsbuildPlugin } from "@rsbuild/core";

import { generateApiTypes } from "@repo/api-client/generator/generateApiTypes";
import { rspack } from "@rsbuild/core";

/**
 * Lets the application import its OpenAPI document as a module. The type checker reads the types of the document
 * through the content mapper of `@repo/api-client`; this plugin gives the bundle the same module, so the enums of the
 * API exist at runtime.
 */
export function ApiTypesPlugin(): RsbuildPlugin {
  return {
    name: "ApiTypesPlugin",
    setup(api) {
      api.transform({ test: /\.openapi\.jsonc$/ }, async ({ code }) => {
        const types = generateApiTypes(JSON.parse(code));
        const module = await rspack.experiments.swc.transform(types, {
          jsc: { parser: { syntax: "typescript" }, target: "esnext" }
        });
        return module.code;
      });
    }
  };
}
