import { expect, test } from "@rstest/core";
// The hooks are rendered on the server, which needs no DOM: it is enough to see that they hand TanStack Query the
// options built for the call, and that the query and the mutation then reach the API.
import { QueryClient } from "@tanstack/react-query";
import { createElement } from "react";
import { renderToString } from "react-dom/server";

import { createQueryHooks } from "../client/queryHooks";
import { createTestClient, json, stubFetch } from "./fixture";

function render<Result>(useHook: () => Result): Result {
  const results: Result[] = [];
  function Component() {
    results.push(useHook());
    return null;
  }
  renderToString(createElement(Component));
  return results[0];
}

test("useQuery registers the query under its method, path and init, and the query calls the API", async () => {
  const { sentRequest } = stubFetch(json({ users: [{ id: "1", name: "Ada" }] }));
  const hooks = createQueryHooks(createTestClient());
  const queryClient = new QueryClient();
  const init = { params: { query: { PageOffset: 2 } } };

  const result = render(() => hooks.useQuery("get", "/users", init, { gcTime: 1000 }, queryClient));

  expect(result.status).toBe("pending");
  const query = queryClient.getQueryCache().find({ queryKey: ["get", "/users", init] });
  expect(query?.options.gcTime).toBe(1000);
  await expect(query?.fetch()).resolves.toEqual({ users: [{ id: "1", name: "Ada" }] });
  expect(sentRequest().url).toBe("https://api.test/users?PageOffset=2");
});

test("useMutation calls the API with what it is given, and fails with the error of a failed answer", async () => {
  const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
  const hooks = createQueryHooks(createTestClient());
  const queryClient = new QueryClient();
  const variables = { params: { path: { id: "7" } }, body: { name: "Ada" } };

  const mutation = render(() => hooks.useMutation("put", "/users/{id}", { retry: false }, queryClient));
  await mutation.mutateAsync(variables);

  expect(sentRequest().method).toBe("PUT");
  expect(sentRequest().url).toBe("https://api.test/users/7");

  stubFetch(json({ title: "Invalid name" }, 400));
  await expect(mutation.mutateAsync(variables)).rejects.toEqual({ title: "Invalid name" });
});
