import {
  type QueryClient,
  type UseMutationOptions,
  type UseMutationResult,
  type UseQueryOptions,
  type UseQueryResult,
  useMutation,
  useQuery
} from "@tanstack/react-query";

import type { FetchClient } from "./fetchClient";
import type {
  ErrorDataOf,
  HttpMethod,
  OperationOf,
  PathsWithMethod,
  QueryDataOf,
  RequestInitOf,
  RequiredKeysOf,
  SuccessDataOf
} from "./types";

import { type ApiCalls, buildMutationOptions, buildQueryOptions } from "./queryOptions";

/**
 * TanStack Query hooks over a typed fetch client. A query is identified by its method, its URL and its init, so
 * `["get", "/api/users"]` invalidates every query of that endpoint whatever parameters it was called with.
 */

type QueryOptionsOf<Data, Error, SelectedData> = Omit<
  UseQueryOptions<Data, Error, SelectedData, readonly unknown[]>,
  "queryKey" | "queryFn"
>;

type QueryArguments<Init, Data, Error, SelectedData> =
  RequiredKeysOf<Init> extends never
    ? [init?: Init, options?: QueryOptionsOf<Data, Error, SelectedData>, queryClient?: QueryClient]
    : [init: Init, options?: QueryOptionsOf<Data, Error, SelectedData>, queryClient?: QueryClient];

export type QueryHooks<Paths> = {
  useQuery: <
    Method extends HttpMethod,
    Path extends PathsWithMethod<Paths, Method>,
    SelectedData = QueryDataOf<OperationOf<Paths, Path, Method>>
  >(
    method: Method,
    path: Path,
    ...rest: QueryArguments<
      RequestInitOf<OperationOf<Paths, Path, Method>>,
      QueryDataOf<OperationOf<Paths, Path, Method>>,
      ErrorDataOf<OperationOf<Paths, Path, Method>>,
      SelectedData
    >
  ) => UseQueryResult<SelectedData, ErrorDataOf<OperationOf<Paths, Path, Method>>>;

  useMutation: <Method extends HttpMethod, Path extends PathsWithMethod<Paths, Method>, Context = unknown>(
    method: Method,
    path: Path,
    options?: Omit<
      UseMutationOptions<
        SuccessDataOf<OperationOf<Paths, Path, Method>>,
        ErrorDataOf<OperationOf<Paths, Path, Method>>,
        RequestInitOf<OperationOf<Paths, Path, Method>>,
        Context
      >,
      "mutationKey" | "mutationFn"
    >,
    queryClient?: QueryClient
  ) => UseMutationResult<
    SuccessDataOf<OperationOf<Paths, Path, Method>>,
    ErrorDataOf<OperationOf<Paths, Path, Method>>,
    RequestInitOf<OperationOf<Paths, Path, Method>>,
    Context
  >;
};

export function createQueryHooks<Paths>(fetchClient: FetchClient<Paths>): QueryHooks<Paths> {
  const calls = fetchClient as unknown as ApiCalls;

  const hooks = {
    useQuery: (method: string, path: string, init?: object, options?: object, queryClient?: QueryClient) =>
      useQuery(buildQueryOptions(calls, method, path, init, options), queryClient),
    useMutation: (method: string, path: string, options?: object, queryClient?: QueryClient) =>
      useMutation(buildMutationOptions(calls, method, path, options), queryClient)
  };

  return hooks as unknown as QueryHooks<Paths>;
}
