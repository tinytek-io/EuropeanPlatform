// What NSwag writes for C# types beyond plain objects: validation attributes, defaults, inheritance, enums that are
// numbers or flags, and entries on a path. Each case here is something NSwag can put in a document.
import { expect, test } from "@rstest/core";

import type { OpenApiDocument } from "../generator/openApiDocument.ts";

import { generateApiTypes } from "../generator/generateApiTypes.ts";

function generate(schemas: Record<string, unknown>, paths: Record<string, unknown> = {}) {
  return generateApiTypes({ openapi: "3.0.0", paths, components: { schemas } } as OpenApiDocument);
}

test("keywords that validate or describe a value do not change its type", () => {
  const types = generate({
    Invoice: {
      type: "object",
      title: "Invoice",
      additionalProperties: false,
      minProperties: 1,
      maxProperties: 9,
      xml: { name: "invoice" },
      properties: {
        amount: { type: "number", format: "decimal", minimum: 0, exclusiveMinimum: true, maximum: 100, multipleOf: 5 },
        code: { type: "string", minLength: 2, maxLength: 8, pattern: "^[A-Z]+$", example: "AB", default: "AB" },
        legacyCode: { type: "string", deprecated: true, "x-deprecatedMessage": "Use code." },
        id: { type: "string", readOnly: true },
        secret: { type: "string", writeOnly: true },
        tags: { type: "array", uniqueItems: true, minItems: 1, maxItems: 5, items: { type: "string" } },
        totals: { type: "object", "x-dictionaryKey": { $ref: "#/components/schemas/Kind" }, additionalProperties: {} },
        custom: { type: "boolean", "x-anything": { any: "value" } }
      }
    },
    Kind: { type: "string", enum: ["A"], "x-enum-descriptions": ["The first"] }
  });

  expect(types).toContain(
    [
      "        Invoice: {",
      "            /** Format: decimal */",
      "            amount: number;",
      "            code: string;",
      "            custom: boolean;",
      "            id: string;",
      "            legacyCode: string;",
      "            secret: string;",
      "            tags: string[];",
      "            totals: {",
      "                [key: string]: unknown;",
      "            };",
      "        };"
    ].join("\n")
  );
});

test("a base type with a discriminator and the types that inherit it are written as a composition", () => {
  const types = generate({
    Animal: {
      type: "object",
      "x-abstract": true,
      discriminator: { propertyName: "kind", mapping: { dog: "#/components/schemas/Dog" } },
      required: ["kind"],
      properties: { kind: { type: "string" } }
    },
    Dog: {
      allOf: [{ $ref: "#/components/schemas/Animal" }, { type: "object", properties: { barks: { type: "boolean" } } }]
    }
  });

  expect(types).toContain(["        Animal: {", "            kind: string;", "        };"].join("\n"));
  expect(types).toContain(
    ['        Dog: components["schemas"]["Animal"] & {', "            barks?: boolean;", "        };"].join("\n")
  );
});

test("a named enum of numbers becomes a runtime enum with its declared member names", () => {
  const types = generate({
    Level: { type: "integer", format: "int32", enum: [0, 1], "x-enumNames": ["Low", "High"], description: "" }
  });

  expect(types).toContain(
    [
      "        /**",
      "         * Format: int32",
      "         * @enum {number}",
      "         */",
      "        Level: Level;"
    ].join("\n")
  );
  expect(types).toContain(["export enum Level {", "    Low = 0,", "    High = 1", "}"].join("\n"));
});

test("a flags enum is typed by its values, as a combination is none of its members", () => {
  const types = generate({
    Access: { type: "integer", enum: [1, 2], "x-enumNames": ["Read", "Write"], "x-enumFlags": true },
    Days: { type: "string", enum: ["Monday", "Friday"], "x-enumFlags": true, nullable: true }
  });

  expect(types).toContain("        Access: number;");
  expect(types).toContain("        Days: string | null;");
  expect(types).toContain(["export enum Access {", "    Read = 1,", "    Write = 2", "}"].join("\n"));
  expect(types).toContain(["export enum Days {", '    Monday = "Monday",', '    Friday = "Friday"', "}"].join("\n"));
});

test("an enum of numbers without member names, or of mixed values, stops the generation", () => {
  expect(() => generate({ Level: { type: "integer", enum: [1, 2] } })).toThrow("The enum 'Level' has no member names");
  expect(() => generate({ Level: { type: "integer", enum: [1, "b"], "x-enumNames": ["A", "B"] } })).toThrow(
    "The enum 'Level' mixes kinds of values"
  );
});

test("an enum of numbers that is not named is written as its values", () => {
  const types = generate({ Job: { type: "object", properties: { priority: { type: "integer", enum: [1, 2] } } } });

  expect(types).toContain("            priority: 1 | 2;");
});

test("a path's own summary, description, servers and extensions are left out", () => {
  const operation = { operationId: "GetA", responses: { 200: { description: "" } } };
  const types = generate(
    {},
    { "/api/a": { summary: "A", description: "The A.", servers: [{ url: "/" }], "x-internal": true, get: operation } }
  );

  expect(types).toContain('        get: operations["GetA"];');
});

test("parameters declared on a path belong to each of its operations, which can declare them again", () => {
  const responses = { 200: { description: "" } };
  const types = generate(
    {},
    {
      "/api/tenants/{id}": {
        parameters: [
          { name: "id", in: "path", required: true, schema: { type: "string" } },
          { name: "page", in: "query", schema: { type: "string" } }
        ],
        get: { operationId: "GetTenant", responses },
        delete: {
          operationId: "DeleteTenant",
          parameters: [{ name: "page", in: "query", required: true, schema: { type: "integer" } }],
          responses
        }
      }
    }
  );

  expect(types).toContain(
    [
      "    GetTenant: {",
      "        parameters: {",
      "            query?: {",
      "                page?: string;",
      "            };",
      "            header?: never;",
      "            path: {",
      "                id: string;",
      "            };"
    ].join("\n")
  );
  expect(types).toContain(
    ["    DeleteTenant: {", "        parameters: {", "            query: {", "                page: number;"].join("\n")
  );
});

test("a keyword that changes the type and is not understood still stops the generation", () => {
  expect(() => generate({ A: { type: "string", not: { enum: ["x"] } } })).toThrow("Unsupported schema keywords: not");
  expect(() => generate({ A: { type: "object", patternProperties: {} } })).toThrow(
    "Unsupported schema keywords: patternProperties"
  );
  expect(() => generate({ A: { type: "array", items: [{ type: "string" }] } })).toThrow("Unsupported schema keywords");
});
