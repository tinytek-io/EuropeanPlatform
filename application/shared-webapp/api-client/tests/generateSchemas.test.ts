import { expect, test } from "@rstest/core";

import type { OpenApiDocument } from "../generator/openApiDocument.ts";

import { generateApiTypes } from "../generator/generateApiTypes.ts";

// The tests also feed the generator documents its types do not allow, as a parsed JSON file can hold anything.
function generate(schemas: Record<string, unknown>) {
  return generateApiTypes({ openapi: "3.0.0", components: { schemas } } as OpenApiDocument);
}

test("a document without paths and operations still has every exported type", () => {
  const types = generate({});

  expect(types).toContain("export type paths = Record<string, never>;");
  expect(types).toContain("export type webhooks = Record<string, never>;");
  expect(types).toContain("    schemas: never;");
  expect(types).toContain("export type $defs = Record<string, never>;");
  expect(types).toContain("export type operations = Record<string, never>;");
});

test("properties are alphabetized, required unless a required list leaves them out, and nullable when declared", () => {
  const types = generate({
    User: {
      type: "object",
      properties: {
        name: { type: "string" },
        age: { type: "integer", format: "int32", nullable: true },
        isActive: { type: "boolean" }
      }
    },
    Patch: { type: "object", required: ["id"], properties: { id: { type: "string" }, name: { type: "string" } } }
  });

  expect(types).toContain(
    [
      "        User: {",
      "            /** Format: int32 */",
      "            age: number | null;",
      "            isActive: boolean;",
      "            name: string;",
      "        };"
    ].join("\n")
  );
  expect(types).toContain(["        Patch: {", "            id: string;", "            name?: string;"].join("\n"));
});

test("a named string enum becomes a runtime enum that the schema refers to", () => {
  const types = generate({ UserRole: { type: "string", enum: ["Member", "Owner"] } });

  expect(types).toContain(["        /** @enum {string} */", "        UserRole: UserRole;"].join("\n"));
  expect(types).toContain(["export enum UserRole {", '    Member = "Member",', '    Owner = "Owner"', "}"].join("\n"));
});

test("an enum uses its declared member names when the values are not the names", () => {
  const types = generate({
    Source: { type: "string", enum: ["manual_override", "plan"], "x-enumNames": ["Manual", "Plan"] }
  });

  expect(types).toContain(['    Manual = "manual_override",', '    Plan = "plan"'].join("\n"));
});

test("references, lists, unions and dictionaries are written as TypeScript types", () => {
  const types = generate({
    Page: {
      type: "object",
      properties: {
        owner: { $ref: "#/components/schemas/User" },
        users: { type: "array", items: { $ref: "#/components/schemas/User" } },
        tags: { type: "array", items: { type: "string", nullable: true } },
        target: { oneOf: [{ $ref: "#/components/schemas/User" }], nullable: true },
        counts: { type: "object", additionalProperties: { type: "integer" } },
        anything: {}
      }
    },
    User: { type: "object", properties: {} }
  });

  expect(types).toContain('            owner: components["schemas"]["User"];');
  expect(types).toContain('            users: components["schemas"]["User"][];');
  expect(types).toContain("            tags: (string | null)[];");
  expect(types).toContain('            target: components["schemas"]["User"] | null;');
  expect(types).toContain(
    ["            counts: {", "                [key: string]: number;", "            };"].join("\n")
  );
  expect(types).toContain("            anything: unknown;");
  expect(types).toContain("        User: Record<string, never>;");
});

test("in a composition a property is optional unless the part requires it", () => {
  const types = generate({
    Base: { type: "object", properties: { title: { type: "string" } } },
    Derived: {
      allOf: [
        { $ref: "#/components/schemas/Base" },
        { type: "object", properties: { errors: { type: "array", items: { type: "string" } } } }
      ]
    }
  });

  expect(types).toContain(
    ['        Derived: components["schemas"]["Base"] & {', "            errors?: string[];", "        };"].join("\n")
  );
});

test("an unsupported document or construct stops the generation with an error that names it", () => {
  expect(() => generateApiTypes({ openapi: "3.1.0" })).toThrow("Only OpenAPI 3.0 documents are supported");
  expect(() => generate({ Range: { type: "integer", not: {} } })).toThrow("Unsupported schema keywords: not");
  expect(() => generate({ Link: { $ref: "other.json#/Link" } })).toThrow("Unsupported reference 'other.json#/Link'");
  expect(() => generate({ Nothing: { type: "null" } })).toThrow("Unsupported schema type 'null'");
  expect(() => generate({ Role: { type: "string", enum: ["not-a-name"] } })).toThrow("cannot be used as an identifier");
});

test("a description cannot end the comment it is written in", () => {
  const types = generate({ User: { type: "object", properties: { name: { type: "string", description: "a */ b" } } } });

  expect(types).toContain("/** @description a *\\/ b */");
});

test("a nullable named enum keeps its null, and its schema is checked like any other", () => {
  const types = generate({ UserRole: { type: "string", enum: ["Member", "Owner"], nullable: true } });

  expect(types).toContain("        UserRole: UserRole | null;");
  expect(() => generate({ UserRole: { type: "string", enum: ["Member"], not: {} } })).toThrow(
    "Unsupported schema keywords: not"
  );
});

test("an enum whose name cannot be an identifier stops the generation", () => {
  expect(() => generate({ "user-role": { type: "string", enum: ["Member"] } })).toThrow(
    "The enum 'user-role' cannot be used as an identifier"
  );
});

test("an enum with another number of member names than values stops the generation", () => {
  expect(() => generate({ Role: { type: "string", enum: ["a", "b"], "x-enumNames": ["A"] } })).toThrow(
    "The enum 'Role' has 2 values but 1 names"
  );
});

test("a composition that also declares properties of its own adds them to its parts", () => {
  const types = generate({
    Base: { type: "object", properties: { id: { type: "string" } } },
    Derived: {
      allOf: [{ $ref: "#/components/schemas/Base" }],
      nullable: true,
      required: ["name"],
      properties: { name: { type: "string" } }
    }
  });

  // An intersection binds tighter than a union, so the null stands beside the whole composition.
  expect(types).toContain(
    ['        Derived: components["schemas"]["Base"] & {', "            name: string;", "        } | null;"].join("\n")
  );
});

test("a list without an item type, and an object without a declared type, are still written", () => {
  const types = generateApiTypes({ openapi: "3.0.0" });
  const schemas = generate({
    Batch: {
      properties: {
        items: { type: "array" },
        settings: { type: "object", additionalProperties: true, properties: { name: { type: "string" } } },
        labels: { additionalProperties: { type: "string" } }
      }
    }
  });

  expect(types).toContain("    schemas: never;");
  expect(schemas).toContain("            items: unknown[];");
  expect(schemas).toContain(
    [
      "            labels: {",
      "                [key: string]: string;",
      "            };",
      "            settings: {",
      "                name: string;",
      "            } & {",
      "                [key: string]: unknown;",
      "            };"
    ].join("\n")
  );
});

test("a reference to a schema whose name is escaped in the pointer is written with the name itself", () => {
  const types = generate({
    "A/B~C D": { type: "object", properties: {} },
    Holder: { type: "object", properties: { value: { $ref: "#/components/schemas/A~1B~0C%20D" } } }
  });

  expect(types).toContain('        "A/B~C D": Record<string, never>;');
  expect(types).toContain('            value: components["schemas"]["A/B~C D"];');
});
