import { createApiClient } from "@repo/infrastructure/http/queryClient";

import type { components, paths } from "./account.openapi.jsonc";

export * from "./account.openapi.jsonc";
export type Schemas = components["schemas"];
export const { api, apiClient, queryClient } = createApiClient<paths>();
