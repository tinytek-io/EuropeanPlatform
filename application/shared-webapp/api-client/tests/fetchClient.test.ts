import { describe, expect, test } from "@rstest/core";

import { createTestClient, json, stubFetch } from "./fixture";

describe("the request", () => {
  test("joins the base URL and the path without a double slash", async () => {
    const { sentRequest } = stubFetch();

    await createTestClient().GET("/users");

    expect(sentRequest().url).toBe("https://api.test/users");
    expect(sentRequest().method).toBe("GET");
  });

  test("leaves the empty items of a list out of the query", async () => {
    const { sentRequest } = stubFetch();
    const roles = ["Owner", null, undefined] as unknown as string[];

    await createTestClient().GET("/users", { params: { query: { Roles: roles } } });

    expect(sentRequest().url).toBe("https://api.test/users?Roles=Owner");
  });

  test("sends a body that is not an object as JSON", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const body = "Ada" as unknown as { name: string };

    await createTestClient().PUT("/users/{id}", { params: { path: { id: "7" } }, body });

    expect(await sentRequest().text()).toBe('"Ada"');
    expect(sentRequest().headers.get("Content-Type")).toBe("application/json");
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

  test("keeps the content type the caller chose for a body", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));

    await createTestClient().PUT("/users/{id}", {
      params: { path: { id: "1" } },
      body: { name: "Ada" },
      headers: { "Content-Type": "application/merge-patch+json" }
    });

    expect(sentRequest().headers.get("Content-Type")).toBe("application/merge-patch+json");
  });

  test("sends header parameters as headers and leaves empty ones out", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const upload = { params: { path: { id: "1" }, header: { "X-Upload-Token": "abc" } }, body: new FormData() };

    await createTestClient().POST("/users/{id}/avatar", upload);
    expect(sentRequest().headers.get("X-Upload-Token")).toBe("abc");

    const { sentRequest: second } = stubFetch(new Response(null, { status: 200 }));
    await createTestClient().POST("/users/{id}/avatar", {
      params: { path: { id: "1" }, header: { "X-Upload-Token": undefined } },
      body: new FormData()
    });
    expect(second().headers.has("X-Upload-Token")).toBe(false);
  });

  test("fails the call when a path parameter has no value, instead of sending the placeholder", async () => {
    const { fetchMock } = stubFetch();
    const client = createTestClient() as unknown as Record<string, (path: string, init?: object) => Promise<unknown>>;

    await expect(client.DELETE("/users/{id}", { params: { path: {} } })).rejects.toThrow(
      "The path parameter 'id' of '/users/{id}' has no value."
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("an upload", () => {
  const avatar = new File(["png"], "avatar.png", { type: "image/png" });

  test("is sent as multipart when the body holds a file, which keeps its name and type", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));

    await createTestClient().POST("/users/{id}/avatar", { params: { path: { id: "1" } }, body: { file: avatar } });

    expect(sentRequest().headers.get("Content-Type")).toMatch(/^multipart\/form-data; boundary=/);
    const file = (await sentRequest().formData()).get("file") as File;
    expect(file.name).toBe("avatar.png");
    expect(file.type).toBe("image/png");
    await expect(file.text()).resolves.toBe("png");
  });

  test("sends a list as one part per item and the other fields as text, and leaves empty fields out", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const files = [new File(["a"], "a.txt"), new File(["b"], "b.txt")];

    const body = { cover: avatar, files, title: "Report", pages: 2, note: null };
    await createTestClient().POST("/documents", { body });

    const formData = await sentRequest().formData();
    expect(formData.getAll("files").map((file) => (file as File).name)).toEqual(["a.txt", "b.txt"]);
    expect(formData.get("title")).toBe("Report");
    expect(formData.get("pages")).toBe("2");
    expect(formData.has("note")).toBe(false);
  });

  test("sends a body that is a file as it is, with the type of the file", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const client = createTestClient() as unknown as Record<string, (path: string, init?: object) => Promise<unknown>>;

    await client.POST("/notes", { body: avatar });

    expect(sentRequest().headers.get("Content-Type")).toBe("image/png");
    await expect(sentRequest().text()).resolves.toBe("png");
  });

  test("takes form data as it is and lets the runtime set the boundary", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));
    const formData = new FormData();
    formData.append("title", "Report");

    await createTestClient().POST("/notes", { body: formData });

    expect(sentRequest().headers.get("Content-Type")).toMatch(/^multipart\/form-data; boundary=/);
    expect((await sentRequest().formData()).get("title")).toBe("Report");
  });

  test("does not let a content type of the caller hide the boundary", async () => {
    const { sentRequest } = stubFetch(new Response(null, { status: 200 }));

    await createTestClient().POST("/users/{id}/avatar", {
      params: { path: { id: "1" } },
      body: { file: avatar },
      headers: { "Content-Type": "multipart/form-data" }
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

  test("is the text of a failed answer that claims another format but is not JSON", async () => {
    const headers = { "Content-Type": "text/html" };
    stubFetch(new Response("<h1>Bad gateway</h1>", { status: 502, headers }));

    const result = await createTestClient().GET("/users");

    expect(result.error).toBe("<h1>Bad gateway</h1>");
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
