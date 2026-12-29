import { createApiClient } from "@repo/infrastructure/http/queryClient";

import type { components, paths } from "./main.openapi.jsonc";

export * from "./main.openapi.jsonc";
export type Schemas = components["schemas"];
export const { api, queryClient } = createApiClient<paths>();
