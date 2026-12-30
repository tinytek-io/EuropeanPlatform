import type { QueryFunctionContext } from "@tanstack/react-query";

/**
 * Builds the TanStack Query options behind the hooks: the key that identifies a query or mutation, and the function
 * that calls the API. They are kept apart from the hooks so they can be tested without rendering anything.
 */

export type ApiCalls = Record<
  string,
  (path: string, init?: unknown) => Promise<{ data?: unknown; error?: unknown; response: Response }>
>;

async function execute(calls: ApiCalls, method: string, path: string, init: unknown) {
  const { data, error, response } = await calls[method.toUpperCase()](path, init);
  if (!response.ok) throw error;
  return data;
}

export function buildQueryOptions(calls: ApiCalls, method: string, path: string, init?: object, options?: object) {
  return {
    queryKey: init === undefined ? [method, path] : [method, path, init],
    // TanStack Query does not accept undefined as the data of a query, so an empty answer is null.
    queryFn: async ({ signal }: Pick<QueryFunctionContext, "signal">) =>
      (await execute(calls, method, path, { ...init, signal })) ?? null,
    ...options
  };
}

export function buildMutationOptions(calls: ApiCalls, method: string, path: string, options?: object) {
  return {
    mutationKey: [method, path],
    mutationFn: (init: unknown) => execute(calls, method, path, init),
    ...options
  };
}
