import { expect, rs, test } from "@rstest/core";

import { createTestClient, json, stubFetch } from "./fixture";

test("requests pass through middleware in the order registered, responses in the reverse order", async () => {
  stubFetch();
  const order: string[] = [];
  const client = createTestClient();
  client.use(
    { onRequest: () => void order.push("request 1"), onResponse: () => void order.push("response 1") },
    { onRequest: () => void order.push("request 2"), onResponse: () => void order.push("response 2") }
  );

  await client.GET("/users");

  expect(order).toEqual(["request 1", "request 2", "response 2", "response 1"]);
});

test("a middleware can replace the request, and the next one sees the replacement", async () => {
  const { sentRequest } = stubFetch();
  const client = createTestClient();
  let seenByNext: string | null = null;
  client.use(
    {
      onRequest: ({ request }) => {
        const headers = new Headers(request.headers);
        headers.set("x-xsrf-token", "token");
        return new Request(request, { headers });
      }
    },
    { onRequest: ({ request }) => void (seenByNext = request.headers.get("x-xsrf-token")) }
  );

  await client.GET("/users");

  expect(seenByNext).toBe("token");
  expect(sentRequest().headers.get("x-xsrf-token")).toBe("token");
});

test("a middleware is told the path template, not the filled-in URL", async () => {
  stubFetch(new Response(null, { status: 200 }));
  const client = createTestClient();
  const onRequest = rs.fn();
  client.use({ onRequest });

  await client.DELETE("/users/{id}", { params: { path: { id: "1" } } });

  expect(onRequest.mock.calls[0][0].schemaPath).toBe("/users/{id}");
});

test("a middleware can replace the response", async () => {
  stubFetch(json({ users: [] }));
  const client = createTestClient();
  client.use({ onResponse: () => json({ users: [{ id: "1", name: "Ada" }] }) });

  const result = await client.GET("/users");

  expect(result.data).toEqual({ users: [{ id: "1", name: "Ada" }] });
});

test("an error thrown by a response middleware fails the call", async () => {
  stubFetch(json({ title: "Bad request" }, 400));
  const client = createTestClient();
  client.use({
    onResponse: ({ response }) => {
      if (!response.ok) throw new Error("normalized");
    }
  });

  await expect(client.GET("/users")).rejects.toThrow("normalized");
});

test("a request that never got an answer fails with the original error", async () => {
  rs.stubGlobal("fetch", rs.fn().mockRejectedValue(new TypeError("Failed to fetch")));
  const client = createTestClient();
  const onRequestError = rs.fn();
  client.use({ onRequestError });

  await expect(client.GET("/users")).rejects.toThrow("Failed to fetch");
  expect(onRequestError.mock.calls[0][0].error).toBeInstanceOf(TypeError);
});

test("a middleware can turn a request error into another error", async () => {
  rs.stubGlobal("fetch", rs.fn().mockRejectedValue(new TypeError("Failed to fetch")));
  const client = createTestClient();
  client.use({
    onRequestError: () => {
      throw new Error("The server could not be reached.");
    }
  });

  await expect(client.GET("/users")).rejects.toThrow("The server could not be reached.");
});

test("a middleware can answer a request error with a response", async () => {
  rs.stubGlobal("fetch", rs.fn().mockRejectedValue(new TypeError("Failed to fetch")));
  const client = createTestClient();
  client.use({ onRequestError: () => json({ users: [] }) });

  const result = await client.GET("/users");

  expect(result.data).toEqual({ users: [] });
});

test("a connection that fails while the body is read goes to the error middleware", async () => {
  const brokenBody = new ReadableStream({ start: (controller) => controller.error(new TypeError("network error")) });
  rs.stubGlobal("fetch", rs.fn().mockResolvedValue(new Response(brokenBody, { status: 200 })));
  const client = createTestClient();
  const onRequestError = rs.fn(() => {
    throw new Error("The server could not be reached.");
  });
  client.use({ onRequestError });

  await expect(client.GET("/users")).rejects.toThrow("The server could not be reached.");
  expect(onRequestError.mock.calls).toHaveLength(1);
});

test("the first middleware that answers a request error ends it, and the response middleware sees the answer", async () => {
  rs.stubGlobal("fetch", rs.fn().mockRejectedValue(new TypeError("Failed to fetch")));
  const client = createTestClient();
  const seen: number[] = [];
  client.use({
    onRequestError: () => {
      throw new Error("The server could not be reached.");
    },
    onResponse: ({ response }) => {
      seen.push(response.status);
    }
  });
  client.use({ onRequestError: () => json({ users: [] }) });

  const result = await client.GET("/users");

  expect(result.data).toEqual({ users: [] });
  expect(seen).toEqual([200]);
});

test("an answer given after the body could not be read passes through the response middleware", async () => {
  const brokenBody = new ReadableStream({ start: (controller) => controller.error(new TypeError("network error")) });
  rs.stubGlobal("fetch", rs.fn().mockResolvedValue(new Response(brokenBody, { status: 200 })));
  const client = createTestClient();
  const seen: number[] = [];
  client.use({
    onRequestError: () => json({ title: "Unauthorized" }, 401),
    onResponse: ({ response }) => {
      seen.push(response.status);
    }
  });

  const result = await client.GET("/users");

  expect(result.error).toEqual({ title: "Unauthorized" });
  expect(seen).toEqual([200, 401]);
});
