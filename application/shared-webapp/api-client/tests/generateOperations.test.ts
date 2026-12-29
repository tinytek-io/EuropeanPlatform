import { expect, test } from "@rstest/core";

import type { OpenApiDocument } from "../generator/openApiDocument.ts";

import { generateApiTypes } from "../generator/generateApiTypes.ts";

const problem = { content: { "application/json": { schema: { $ref: "#/components/schemas/Problem" } } } };

// The tests also feed the generator documents its types do not allow, as a parsed JSON file can hold anything.
function generate(paths: Record<string, unknown>) {
  return generateApiTypes({
    openapi: "3.0.0",
    paths,
    components: { schemas: { Problem: { type: "object", properties: {} } } }
  } as OpenApiDocument);
}

test("a path lists every method, pointing at the operation of the ones it has", () => {
  const types = generate({
    "/api/users": { get: { operationId: "GetUsers", responses: { 200: { description: "" } } } }
  });

  expect(types).toContain(
    [
      '    "/api/users": {',
      "        parameters: {",
      "            query?: never;",
      "            header?: never;",
      "            path?: never;",
      "            cookie?: never;",
      "        };",
      '        get: operations["GetUsers"];',
      "        put?: never;"
    ].join("\n")
  );
});

test("parameters are grouped by location, which is required when one of its parameters is", () => {
  const types = generate({
    "/api/users/{id}": {
      get: {
        operationId: "GetUser",
        parameters: [
          { name: "id", in: "path", required: true, schema: { type: "string" } },
          { name: "Search", in: "query", schema: { type: "string", nullable: true } },
          { name: "PageOffset", in: "query", schema: { type: "integer", format: "int32" } }
        ],
        responses: { 200: { description: "" } }
      }
    }
  });

  expect(types).toContain(
    [
      "            query?: {",
      "                PageOffset?: number;",
      "                Search?: string | null;",
      "            };",
      "            header?: never;",
      "            path: {",
      "                id: string;",
      "            };"
    ].join("\n")
  );
});

test("a parameter the document lists twice is written once", () => {
  const id = { name: "id", in: "path", required: true, schema: { type: "string" } };
  const types = generate({
    "/api/users/{id}": {
      get: { operationId: "GetUser", parameters: [id, id], responses: { 200: { description: "" } } }
    }
  });

  expect(types.match(/ {16}id: string;/g)).toHaveLength(1);
});

test("the request body and each response are typed by media type", () => {
  const types = generate({
    "/api/users": {
      post: {
        operationId: "CreateUser",
        requestBody: {
          required: true,
          content: {
            "application/json": {
              schema: { type: "object", properties: { email: { type: "string" } } }
            }
          }
        },
        responses: { 200: { description: "" }, 400: { description: "", ...problem } }
      }
    }
  });

  expect(types).toContain(
    [
      "        requestBody: {",
      "            content: {",
      '                "application/json": {',
      "                    email: string;",
      "                };",
      "            };",
      "        };"
    ].join("\n")
  );
  expect(types).toContain(
    [
      "            200: {",
      "                headers: {",
      "                    [name: string]: unknown;",
      "                };",
      "                content?: never;",
      "            };",
      "            400: {",
      "                headers: {",
      "                    [name: string]: unknown;",
      "                };",
      "                content: {",
      '                    "application/json": components["schemas"]["Problem"];',
      "                };",
      "            };"
    ].join("\n")
  );
});

test("an operation without a request body says so, and one whose body is optional marks it optional", () => {
  const body = { content: { "application/json": { schema: { type: "string" } } } };
  const types = generate({
    "/api/a": { delete: { operationId: "DeleteA", responses: { 200: { description: "" } } } },
    "/api/b": { put: { operationId: "PutB", requestBody: body, responses: { 200: { description: "" } } } }
  });

  expect(types).toContain("        requestBody?: never;");
  expect(types).toContain("        requestBody?: {");
});

test("a path the generator cannot type correctly stops the generation", () => {
  const operation = { responses: { 200: { description: "" } } };

  expect(() => generate({ "/api/a": { get: operation } })).toThrow("The operation 'get /api/a' has no operationId");
  expect(() => generate({ "/api/a": { $ref: "#/a" } })).toThrow("has unsupported entries: $ref");
});

test("a parameter, request body or response the generator would leave out stops the generation", () => {
  const responses = { 200: { description: "" } };
  const get = (operation: Record<string, unknown>) => ({ "/api/a": { get: { operationId: "GetA", ...operation } } });

  expect(() => generate(get({ parameters: [{ $ref: "#/components/parameters/Id" }], responses }))).toThrow(
    "has a parameter that is a reference"
  );
  expect(() => generate(get({ parameters: [{ name: "id", in: "body" }], responses }))).toThrow("is in 'body'");
  expect(() => generate(get({ requestBody: { $ref: "#/components/requestBodies/A" }, responses }))).toThrow(
    "has a request body that is a reference"
  );
  expect(() => generate(get({ responses: { 200: { $ref: "#/components/responses/A" } } }))).toThrow(
    "The response 200 of 'GetA' is a reference"
  );
});

test("an operation whose id is not an identifier is written with a quoted name", () => {
  const types = generate({ "/api/a": { get: { operationId: "get-a", responses: { 200: { description: "" } } } } });

  expect(types).toContain('get: operations["get-a"];');
  expect(types).toContain('    "get-a": {');
});

test("a TRACE operation stops the generation, as a browser cannot send it", () => {
  const trace = { operationId: "TraceA", responses: { 200: { description: "" } } };

  expect(() => generate({ "/api/a": { trace } })).toThrow("The operation 'trace /api/a' cannot be called");
});

test("an upload is typed with a Blob for each file, which a File is", () => {
  const types = generate({
    "/api/users/me/update-avatar": {
      post: {
        operationId: "UpdateAvatar",
        requestBody: {
          content: {
            "multipart/form-data": {
              schema: { type: "object", properties: { file: { type: "string", format: "binary", nullable: true } } }
            }
          }
        },
        responses: { 200: { description: "" } }
      }
    }
  });

  expect(types).toContain(
    [
      '                "multipart/form-data": {',
      "                    /** Format: binary */",
      "                    file: Blob | null;",
      "                };"
    ].join("\n")
  );
});

test("a response that is not a status code is quoted, and one without content says so", () => {
  const types = generate({
    "/api/a": { get: { operationId: "GetA", responses: { "2XX": problem, default: { description: "" } } } }
  });

  expect(types).toContain(
    [
      '            "2XX": {',
      "                headers: {",
      "                    [name: string]: unknown;",
      "                };",
      "                content: {",
      '                    "application/json": components["schemas"]["Problem"];',
      "                };",
      "            };",
      '            "default": {',
      "                headers: {",
      "                    [name: string]: unknown;",
      "                };",
      "                content?: never;",
      "            };"
    ].join("\n")
  );
});

test("a parameter or a media type without a schema is unknown, and a parameter name is quoted when needed", () => {
  const types = generate({
    "/api/a": {
      post: {
        operationId: "PostA",
        parameters: [
          { name: "X-Trace-Id", in: "header", required: true },
          { name: "filter", in: "query" }
        ],
        requestBody: { content: { "application/octet-stream": {} } },
        responses: {}
      }
    }
  });

  expect(types).toContain(["            query?: {", "                filter?: unknown;", "            };"].join("\n"));
  expect(types).toContain(
    ["            header: {", '                "X-Trace-Id": unknown;', "            };"].join("\n")
  );
  expect(types).toContain(
    ["        requestBody?: {", "            content: {", '                "application/octet-stream": unknown;'].join(
      "\n"
    )
  );
});

test("an operation without responses or parameters is still written", () => {
  const types = generate({ "/api/a": { get: { operationId: "GetA" } } });

  expect(types).toContain(["        requestBody?: never;", "        responses: {", "        };"].join("\n"));
});
