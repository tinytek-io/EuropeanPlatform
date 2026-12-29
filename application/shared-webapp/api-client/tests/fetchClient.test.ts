import { describe, expect, test } from "@rstest/core";

import { createTestClient, json, stubFetch } from "./fixture";

describe("the request", () => {
  test("joins the base URL and the path without a double slash", async () => {
    const { sentRequest } = stubFetch();

    await createTestClient().GET("/users");

    expect(sentRequest().url).toBe("https://api.test/users");
    expect(sentRequest().method).toBe("GET");
  });

  test("fills in and encodes path parameters", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));

    await createTestClient().DELETE("/users/{id}", { params: { path: { id: "a/b c" } } });

    expect(sentRequest().url).toBe("https://api.test/users/a%2Fb%20c");
    expect(sentRequest().method).toBe("DELETE");
  });

  test("leaves empty query parameters out and repeats a list", async () => {
    const { sentRequest } = stubFetch();

    await createTestClient().GET("/users", {
      params: { query: { PageOffset: 2, Roles: ["Owner", "Admin"], Search: null } }
    });

    expect(sentRequest().url).toBe("https://api.test/users?PageOffset=2&Roles=Owner&Roles=Admin");
  });

  test("sends a body as JSON", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));

    await createTestClient().PUT("/users/{id}", { params: { path: { id: "1" } }, body: { name: "Ada" } });

    expect(sentRequest().headers.get("Content-Type")).toBe("application/json");
    await expect(sentRequest().json()).resolves.toEqual({ name: "Ada" });
  });

  test("sends form data as multipart and lets the runtime set the boundary", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const formData = new FormData();
    formData.append("name", "Ada");

    await createTestClient().PUT("/users/{id}", {
      params: { path: { id: "1" } },
      body: formData as unknown as { name: string }
    });

    expect(sentRequest().headers.get("Content-Type")).toMatch(/^multipart\/form-data; boundary=/);
  });

  test("sends the given headers and the abort signal", async () => {
    const { sentRequest } = stubFetch();
    const controller = new AbortController();

    await createTestClient().GET("/users", { headers: { "X-Trace": "abc" }, signal: controller.signal });
    controller.abort();

    expect(sentRequest().headers.get("X-Trace")).toBe("abc");
    expect(sentRequest().signal.aborted).toBe(true);
  });
});

test("HEAD and OPTIONS requests can be sent", async () => {
  const { fetchMock } = stubFetch(new Response(null, { status: 200 }));
  const client = createTestClient() as unknown as Record<string, (path: string) => Promise<unknown>>;

  await client.HEAD("/users");
  await client.OPTIONS("/users");

  expect(fetchMock.mock.calls.map(([request]) => request.method)).toEqual(["HEAD", "OPTIONS"]);
});

describe("the result", () => {
  test("is the parsed data of a successful answer", async () => {
    stubFetch(json({ users: [{ id: "1", name: "Ada" }] }));

    const result = await createTestClient().GET("/users");

    expect(result.data).toEqual({ users: [{ id: "1", name: "Ada" }] });
    expect(result.error).toBeUndefined();
    expect(result.response.status).toBe(200);
  });

  test("is the parsed error of a failed answer", async () => {
    stubFetch(json({ title: "Bad request" }, 400));

    const result = await createTestClient().GET("/users");

    expect(result.error).toEqual({ title: "Bad request" });
    expect(result.data).toBeUndefined();
  });

  test("has no data when the answer has no body", async () => {
    stubFetch(new Response(null, { status: 204 }));
    expect((await createTestClient().GET("/users")).data).toBeUndefined();

    stubFetch(new Response("", { status: 200 }));
    expect((await createTestClient().GET("/users")).data).toBeUndefined();
  });

  test("is the text of a failed answer that is not JSON", async () => {
    stubFetch(new Response("Bad gateway", { status: 502 }));

    const result = await createTestClient().GET("/users");

    expect(result.error).toBe("Bad gateway");
  });

  test("is the unchanged text of a plain text answer, even when it reads as JSON", async () => {
    stubFetch(new Response("123", { status: 200, headers: { "Content-Type": "text/plain; charset=utf-8" } }));

    const result = await createTestClient().GET("/users");

    expect(result.data).toBe("123");
  });

  test("fails the call when a successful answer is not JSON", async () => {
    const headers = { "Content-Type": "text/html" };
    stubFetch(new Response("<!doctype html><title>App</title>", { status: 200, headers }));

    await expect(createTestClient().GET("/users")).rejects.toThrow("is not JSON");
  });
});
