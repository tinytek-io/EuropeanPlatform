import { expect, rs, test } from "@rstest/core";

import { type ApiCalls, buildMutationOptions, buildQueryOptions } from "../client/queryOptions";
import { json } from "./fixture";

function callsAnswering(result: { data?: unknown; error?: unknown; response: Response }) {
  const call = rs.fn(async (_path: string, _init?: unknown) => result);
  const calls: ApiCalls = { GET: call, PUT: call };
  return { call, calls };
}

const signal = new AbortController().signal;

test("a query is identified by its method and path, and by its init when it has one", () => {
  const { calls } = callsAnswering({ response: json({}) });
  const init = { params: { query: { Search: "ada" } } };

  expect(buildQueryOptions(calls, "get", "/users").queryKey).toEqual(["get", "/users"]);
  expect(buildQueryOptions(calls, "get", "/users", init).queryKey).toEqual(["get", "/users", init]);
});

test("a query calls the API with its init and the abort signal, and returns the data", async () => {
  const { call, calls } = callsAnswering({ data: { users: [] }, response: json({}) });
  const init = { params: { query: { Search: "ada" } } };

  const data = await buildQueryOptions(calls, "get", "/users", init).queryFn({ signal });

  expect(data).toEqual({ users: [] });
  expect(call).toHaveBeenCalledWith("/users", { ...init, signal });
});

test("a query with an empty answer returns null, because a query cannot hold undefined", async () => {
  const { calls } = callsAnswering({ response: new Response(null, { status: 204 }) });

  await expect(buildQueryOptions(calls, "get", "/users").queryFn({ signal })).resolves.toBeNull();
});

test("a query throws the error of a failed answer", async () => {
  const { calls } = callsAnswering({ error: { title: "Bad request" }, response: json({}, 400) });

  await expect(buildQueryOptions(calls, "get", "/users").queryFn({ signal })).rejects.toEqual({
    title: "Bad request"
  });
});

test("a failed answer without a body still fails the query", async () => {
  const { calls } = callsAnswering({ response: new Response(null, { status: 500 }) });

  await expect(buildQueryOptions(calls, "get", "/users").queryFn({ signal })).rejects.toBeUndefined();
});

test("the options given by the caller are kept", () => {
  const { calls } = callsAnswering({ response: json({}) });

  const options = buildQueryOptions(calls, "get", "/users", undefined, { enabled: false, staleTime: 1000 });

  expect(options).toMatchObject({ enabled: false, staleTime: 1000, queryKey: ["get", "/users"] });
});

test("a mutation is identified by its method and path, and calls the API with what it is given", async () => {
  const { call, calls } = callsAnswering({ data: undefined, response: new Response(null, { status: 200 }) });
  const variables = { params: { path: { id: "1" } }, body: { name: "Ada" } };

  const options = buildMutationOptions(calls, "put", "/users/{id}", { retry: 0 });
  const data = await options.mutationFn(variables);

  expect(options).toMatchObject({ mutationKey: ["put", "/users/{id}"], retry: 0 });
  expect(call).toHaveBeenCalledWith("/users/{id}", variables);
  expect(data).toBeUndefined();
});

test("a mutation throws the error of a failed answer", async () => {
  const { calls } = callsAnswering({ error: { title: "Conflict" }, response: json({}, 409) });

  await expect(buildMutationOptions(calls, "put", "/users/{id}").mutationFn({})).rejects.toEqual({
    title: "Conflict"
  });
});
