import { expect, test } from "@rstest/core";

import { createFetchClient } from "../client/fetchClient";
import { createQueryHooks } from "../client/queryHooks";
import { createTestClient, stubFetch, type User } from "./fixture";

/**
 * The type safety of the client. Each `@ts-expect-error` below is a call that must NOT compile: if the types ever
 * stop catching it, the build's type check fails on the unused directive. The function is never called.
 */
export function typeChecks() {
  const client = createTestClient();
  const api = createQueryHooks(client);

  // @ts-expect-error an unknown path
  void client.GET("/does-not-exist");
  // @ts-expect-error no path can be called on an API without paths
  void createFetchClient<Record<string, never>>({ baseUrl: "https://api.test" }).GET("/anything");
  // @ts-expect-error a method the path does not have
  void client.POST("/users");
  // @ts-expect-error a required path parameter is missing
  void client.DELETE("/users/{id}");
  // @ts-expect-error an unknown query parameter
  void client.GET("/users", { params: { query: { NotAParameter: 1 } } });
  // @ts-expect-error a body property of the wrong name
  void client.PUT("/users/{id}", { params: { path: { id: "1" } }, body: { title: "Ada" } });
  // @ts-expect-error a body on an operation that takes none
  void client.DELETE("/users/{id}", { params: { path: { id: "1" } }, body: { name: "Ada" } });
  // @ts-expect-error a file field that is given a text
  void client.POST("/users/{id}/avatar", { params: { path: { id: "1" } }, body: { file: "avatar.png" } });
  // @ts-expect-error an upload without its file would not be sent as multipart
  void client.POST("/users/{id}/avatar", { params: { path: { id: "1" } }, body: { file: null } });
  // @ts-expect-error a list of files may be empty, so a form with only a list is given as form data
  void client.POST("/attachments", { body: { files: [new File([], "a.txt")] } });
  // @ts-expect-error form data for an operation that takes JSON
  void client.PUT("/users/{id}", { params: { path: { id: "1" } }, body: new FormData() });
  // @ts-expect-error a form without a file field is only sent as multipart when it is given as form data
  void client.POST("/notes", { body: { title: "Report" } });

  // @ts-expect-error an unknown path
  api.useQuery("get", "/does-not-exist");
  // @ts-expect-error a required path parameter is missing
  api.useMutation("delete", "/users/{id}").mutate({});

  // What compiles is typed from the API.
  const users: User[] | undefined = api.useQuery("get", "/users").data?.users;
  const selected: number | undefined = api.useQuery("get", "/users", {}, { select: (data) => data.users.length }).data;
  api.useMutation("put", "/users/{id}").mutate({ params: { path: { id: "1" } }, body: { name: "Ada" } });
  // An upload takes its fields as an object, or as form data.
  const file = new File([], "avatar.png");
  void client.POST("/users/{id}/avatar", { params: { path: { id: "1" } }, body: { file } });
  void client.POST("/users/{id}/avatar", { params: { path: { id: "1" } }, body: new FormData() });
  api.useMutation("post", "/users/{id}/avatar").mutate({ params: { path: { id: "1" } }, body: { file } });
  // A query of an operation that answers without a body holds null, not undefined.
  const empty: null | undefined = api.useQuery("delete", "/users/{id}", { params: { path: { id: "1" } } }).data;
  return [users, selected, empty];
}

test("the data and the error of a call are typed from the API", async () => {
  stubFetch();

  const result = await createTestClient().GET("/users");
  const users: User[] | undefined = result.data?.users;
  const title: string | null | undefined = result.error?.title;

  expect(users).toEqual([]);
  expect(title).toBeUndefined();
});
