// Turns an OpenAPI 3.0 document into the TypeScript types the API client is typed with: `paths`, `components`,
// `operations`, and one runtime `enum` per named string enum. It writes plain text and depends on nothing, not even
// the TypeScript compiler, so it keeps working whatever compiler the frontends use. Node runs these files as they
// are, so they only use TypeScript syntax that can be erased.
//
// It covers what NSwag writes for an API, not all of OpenAPI. Keywords that only validate or describe a value are
// left out. Any other construct it does not know stops the generation with an error that names it, so nothing is
// ever typed wrongly in silence.
import type {
  GenerationContext,
  NamedEnum,
  NamedOperation,
  OpenApiDocument,
  Operation,
  PathItem,
  Schema
} from "./openApiDocument.ts";

import { writeOperation } from "./writeOperation.ts";
import { compareNames, identifierPattern, indent, writeMember } from "./writeSchema.ts";

const httpMethods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];
const parameterLocations = ["query", "header", "path", "cookie"];
// Entries of a path that say nothing about its operations. Extensions, which start with `x-`, are left out too.
const pathEntriesWithoutType = ["description", "parameters", "servers", "summary"];

/** Turns a parsed OpenAPI 3.0 document into the content of the generated TypeScript file. */
export function generateApiTypes(document: OpenApiDocument): string {
  if (typeof document.openapi !== "string" || !document.openapi.startsWith("3.0")) {
    throw new Error(`Only OpenAPI 3.0 documents are supported, but the document says '${document.openapi}'.`);
  }

  const schemas = document.components?.schemas ?? {};
  const context: GenerationContext = { enums: collectEnums(schemas), operations: [] };

  const lines = [
    "/**",
    " * This file was auto-generated from the API's OpenAPI document.",
    " * Do not make direct changes to the file.",
    " */",
    "",
    ...writePaths(document.paths ?? {}, context),
    "export type webhooks = Record<string, never>;",
    ...writeComponents(schemas, context),
    "export type $defs = Record<string, never>;",
    ...writeOperationsAndEnums(context)
  ];

  return `${lines.join("\n")}\n`;
}

// A named enum becomes a real `enum`, so the frontends can use its members as values. Its values are all strings or
// all numbers, depending on how the API serializes the enum.
function collectEnums(schemas: Record<string, Schema>): Map<string, NamedEnum> {
  const enums = new Map<string, NamedEnum>();
  for (const [name, schema] of Object.entries(schemas)) {
    if (!Array.isArray(schema.enum)) continue;
    if (!identifierPattern.test(name)) {
      throw new Error(`The enum '${name}' cannot be used as an identifier.`);
    }
    const values = schema.enum.filter((member) => typeof member === "string" || typeof member === "number");
    const valueType = typeof values[0] === "number" ? "number" : "string";
    if (values.length !== schema.enum.length || values.some((value) => typeof value !== valueType)) {
      throw new Error(`The enum '${name}' mixes kinds of values. Its values must all be strings or all be numbers.`);
    }
    const memberNames = schema["x-enumNames"] ?? (valueType === "string" ? values.map(String) : undefined);
    if (memberNames === undefined) {
      throw new Error(`The enum '${name}' has no member names, which an enum of numbers needs.`);
    }
    if (memberNames.length !== values.length) {
      throw new Error(`The enum '${name}' has ${values.length} values but ${memberNames.length} names.`);
    }
    enums.set(name, {
      members: values.map((value, index) => ({ name: memberNames[index], value })),
      valueType,
      isFlags: schema["x-enumFlags"] === true
    });
  }
  return enums;
}

function writePaths(paths: Record<string, PathItem>, context: GenerationContext): string[] {
  const urls = Object.keys(paths).sort(compareNames);
  if (urls.length === 0) return ["export type paths = Record<string, never>;"];

  const lines = ["export type paths = {"];
  for (const url of urls) {
    const pathItem = paths[url];

    lines.push(`${indent(1)}${JSON.stringify(url)}: {`);
    lines.push(`${indent(2)}parameters: {`);
    for (const location of parameterLocations) lines.push(`${indent(3)}${location}?: never;`);
    lines.push(`${indent(2)}};`);
    for (const method of httpMethods) {
      const operation = pathItem[method] as Operation | undefined;
      if (operation === undefined) {
        lines.push(`${indent(2)}${method}?: never;`);
        continue;
      }
      if (!isNamed(operation)) {
        throw new Error(`The operation '${method} ${url}' has no operationId.`);
      }
      if (method === "trace") {
        throw new Error(`The operation 'trace ${url}' cannot be called: browsers do not send TRACE requests.`);
      }
      // The parameters of the path come first, so the operation's own win when it declares one again.
      context.operations.push({
        ...operation,
        parameters: [...(pathItem.parameters ?? []), ...(operation.parameters ?? [])]
      });
      lines.push(`${indent(2)}${method}: operations[${JSON.stringify(operation.operationId)}];`);
    }
    const unknownKeys = Object.keys(pathItem).filter(
      (key) => !httpMethods.includes(key) && !pathEntriesWithoutType.includes(key) && !key.startsWith("x-")
    );
    if (unknownKeys.length > 0) {
      throw new Error(`The path '${url}' has unsupported entries: ${unknownKeys.join(", ")}.`);
    }
    lines.push(`${indent(1)}};`);
  }
  lines.push("};");
  return lines;
}

function isNamed(operation: { operationId?: string }): operation is NamedOperation {
  return typeof operation.operationId === "string";
}

function writeComponents(schemas: Record<string, Schema>, context: GenerationContext): string[] {
  const lines = ["export type components = {"];
  const names = Object.keys(schemas).sort(compareNames);
  if (names.length === 0) {
    lines.push(`${indent(1)}schemas: never;`);
  } else {
    lines.push(`${indent(1)}schemas: {`);
    for (const name of names) {
      lines.push(...writeMember(name, schemas[name], false, 2, context, name));
    }
    lines.push(`${indent(1)}};`);
  }
  for (const section of ["responses", "parameters", "requestBodies", "headers", "pathItems"]) {
    lines.push(`${indent(1)}${section}: never;`);
  }
  lines.push("};");
  return lines;
}

function writeOperationsAndEnums(context: GenerationContext): string[] {
  const enumLines: string[] = [];
  for (const [name, { members }] of [...context.enums].sort(([left], [right]) => compareNames(left, right))) {
    enumLines.push(`export enum ${name} {`);
    members.forEach((member, index) => {
      if (!identifierPattern.test(member.name)) {
        throw new Error(`The member '${member.name}' of the enum '${name}' cannot be used as an identifier.`);
      }
      const separator = index < members.length - 1 ? "," : "";
      enumLines.push(`${indent(1)}${member.name} = ${JSON.stringify(member.value)}${separator}`);
    });
    enumLines.push("}");
  }

  if (context.operations.length === 0) {
    return [...enumLines, "export type operations = Record<string, never>;"];
  }

  const lines = ["export interface operations {"];
  for (const operation of context.operations) {
    lines.push(...writeOperation(operation, context));
  }
  lines.push("}");
  return [...lines, ...enumLines];
}
