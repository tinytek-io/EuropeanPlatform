import { rs } from "@rstest/core";

import { createFetchClient } from "../client/fetchClient";

/** A small API in the shape the generator writes, used to type the client in tests. */
export type paths = {
  "/users": {
    get: {
      parameters: {
        query?: { PageOffset?: number; Roles?: string[]; Search?: string | null };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        200: { headers: { [name: string]: unknown }; content: { "application/json": { users: User[] } } };
        400: { headers: { [name: string]: unknown }; content: { "application/json": Problem } };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
  };
  "/users/{id}": {
    get?: never;
    put: {
      parameters: { query?: never; header?: never; path: { id: string }; cookie?: never };
      requestBody: { content: { "application/json": { name: string } } };
      responses: {
        200: { headers: { [name: string]: unknown }; content?: never };
        400: { headers: { [name: string]: unknown }; content: { "application/json": Problem } };
      };
    };
    post?: never;
    delete: {
      parameters: { query?: never; header?: never; path: { id: string }; cookie?: never };
      requestBody?: never;
      responses: {
        200: { headers: { [name: string]: unknown }; content?: never };
        400: { headers: { [name: string]: unknown }; content: { "application/json": Problem } };
      };
    };
  };
  "/users/{id}/avatar": {
    post: {
      parameters: { query?: never; header?: { "X-Upload-Token"?: string }; path: { id: string }; cookie?: never };
      requestBody: { content: { "multipart/form-data": { file: Blob | null } } };
      responses: { 200: { headers: { [name: string]: unknown }; content?: never } };
    };
  };
  "/documents": {
    post: {
      parameters: { query?: never; header?: never; path?: never; cookie?: never };
      requestBody: {
        content: {
          "multipart/form-data": { cover: Blob; files: Blob[]; title: string; pages: number; note?: string | null };
        };
      };
      responses: { 200: { headers: { [name: string]: unknown }; content?: never } };
    };
  };
  "/attachments": {
    post: {
      parameters: { query?: never; header?: never; path?: never; cookie?: never };
      requestBody: { content: { "multipart/form-data": { files: Blob[] } } };
      responses: { 200: { headers: { [name: string]: unknown }; content?: never } };
    };
  };
  "/notes": {
    post: {
      parameters: { query?: never; header?: never; path?: never; cookie?: never };
      requestBody: { content: { "multipart/form-data": { title: string } } };
      responses: { 200: { headers: { [name: string]: unknown }; content?: never } };
    };
  };
};

export type User = { id: string; name: string };
export type Problem = { title: string | null };

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

/** Replaces the global fetch with one that answers every request with a copy of the given response. */
export function stubFetch(response: Response = json({ users: [] })) {
  const fetchMock = rs.fn(async (_request: Request) => response.clone());
  rs.stubGlobal("fetch", fetchMock);
  return {
    fetchMock,
    sentRequest: () => fetchMock.mock.calls[0][0]
  };
}

export function createTestClient() {
  return createFetchClient<paths>({ baseUrl: "https://api.test/" });
}
