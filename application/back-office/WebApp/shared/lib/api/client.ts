import { createApiClient } from "@repo/infrastructure/http/queryClient";

import type { components, paths } from "./back-office.openapi.jsonc";

export * from "./back-office.openapi.jsonc";
export type Schemas = components["schemas"];
export const { api, apiClient, queryClient } = createApiClient<paths>();
