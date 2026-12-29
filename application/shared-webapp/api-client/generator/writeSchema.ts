// Writes the TypeScript type of an OpenAPI schema, and the members and comments built from schemas.
import type { GenerationContext, Schema } from "./openApiDocument.ts";

const indentation = "    ";
export const identifierPattern = /^[A-Za-z_$][A-Za-z0-9_$]*$/;
const knownSchemaKeywords = new Set([
  "$ref",
  "additionalProperties",
  "allOf",
  "anyOf",
  "description",
  "enum",
  "format",
  "items",
  "nullable",
  "oneOf",
  "properties",
  "required",
  "type",
  "x-abstract",
  "x-enumNames"
]);

// One `name: type;` member with its comment, where the type may span several lines.
export function writeMember(
  name: string,
  schema: Schema,
  isOptional: boolean,
  depth: number,
  context: GenerationContext,
  enumName?: string
): string[] {
  const isEnum = enumName !== undefined && context.enums.has(enumName);
  const lines = writeComment(schema, depth, isEnum);
  // The schema of a named enum is checked like any other; only its values are replaced with the name of the enum.
  const writtenType = writeType(schema, depth, context);
  const type = isEnum ? (schema.nullable === true ? `${enumName} | null` : enumName) : writtenType;
  const key = identifierPattern.test(name) ? name : JSON.stringify(name);
  lines.push(`${indent(depth)}${key}${isOptional ? "?" : ""}: ${type};`);
  return lines;
}

function writeComment(schema: Schema, depth: number, isEnum: boolean): string[] {
  const notes: string[] = [];
  if (typeof schema.format === "string") notes.push(`Format: ${schema.format}`);
  if (typeof schema.description === "string" && schema.description !== "")
    // A description may hold the characters that end a comment.
    notes.push(`@description ${schema.description.replaceAll("*/", "*\\/")}`);
  if (isEnum) notes.push("@enum {string}");
  if (notes.length === 0) return [];
  if (notes.length === 1 && !notes[0].includes("\n")) return [`${indent(depth)}/** ${notes[0]} */`];
  return [
    `${indent(depth)}/**`,
    ...notes.flatMap((note) => note.split("\n")).map((line) => `${indent(depth)} * ${line}`),
    `${indent(depth)} */`
  ];
}

export function writeType(schema: Schema, depth: number, context: GenerationContext): string {
  const unknownKeywords = Object.keys(schema).filter((keyword) => !knownSchemaKeywords.has(keyword));
  if (unknownKeywords.length > 0) {
    throw new Error(`Unsupported schema keywords: ${unknownKeywords.join(", ")}.`);
  }

  const type = writeNonNullableType(schema, depth, context);
  return schema.nullable === true && type !== "unknown" ? `${type} | null` : type;
}

function writeNonNullableType(schema: Schema, depth: number, context: GenerationContext): string {
  if (typeof schema.$ref === "string") return writeReference(schema.$ref);

  if (Array.isArray(schema.enum)) {
    return schema.enum.map((member) => JSON.stringify(member)).join(" | ");
  }

  const alternatives = schema.oneOf ?? schema.anyOf;
  if (alternatives !== undefined) {
    const types = alternatives.map((alternative) => writeType(alternative, depth, context));
    return [...new Set(types)].join(" | ");
  }

  if (schema.allOf !== undefined) {
    // Inside a composition a property is only required when the part says so: another part may supply it.
    const parts = schema.allOf.map((part) =>
      parenthesize(writeType(part.properties === undefined ? part : { required: [], ...part }, depth, context))
    );
    if (schema.properties !== undefined || schema.additionalProperties !== undefined) {
      const { allOf: _allOf, nullable: _nullable, ...ownSchema } = schema;
      parts.push(writeObject({ ...ownSchema, type: "object" }, depth, context));
    }
    return parts.join(" & ");
  }

  switch (schema.type) {
    case "string":
      // A file, as an upload sends it. A File is a Blob.
      return schema.format === "binary" ? "Blob" : "string";
    case "integer":
    case "number":
      return "number";
    case "boolean":
      return "boolean";
    case "array": {
      const itemType = writeType(schema.items ?? {}, depth, context);
      return `${parenthesize(itemType)}[]`;
    }
    case "object":
      return writeObject(schema, depth, context);
    case undefined:
      return schema.properties !== undefined || schema.additionalProperties !== undefined
        ? writeObject(schema, depth, context)
        : "unknown";
    default:
      throw new Error(`Unsupported schema type '${schema.type}'.`);
  }
}

function writeObject(schema: Schema, depth: number, context: GenerationContext): string {
  const properties = schema.properties ?? {};
  const names = Object.keys(properties).sort(compareNames);
  const lines: string[] = [];

  for (const name of names) {
    // Without a `required` list every property is required: the APIs always send all of them.
    const isOptional = Array.isArray(schema.required) && !schema.required.includes(name);
    lines.push(...writeMember(name, properties[name], isOptional, depth + 1, context));
  }

  const additional = schema.additionalProperties;
  const additionalType =
    additional === true
      ? "unknown"
      : typeof additional === "object" && additional !== null
        ? writeType(additional, depth + 1, context)
        : undefined;

  if (additionalType === undefined) {
    return lines.length === 0 ? "Record<string, never>" : block(lines, depth);
  }

  // Declared properties and an index signature are kept apart, so a declared property need not fit the signature.
  const indexSignature = block([`${indent(depth + 1)}[key: string]: ${additionalType};`], depth);
  return lines.length === 0 ? indexSignature : `${block(lines, depth)} & ${indexSignature}`;
}

function block(lines: string[], depth: number): string {
  return `{\n${lines.join("\n")}\n${indent(depth)}}`;
}

function writeReference(reference: string): string {
  const prefix = "#/components/schemas/";
  if (!reference.startsWith(prefix)) throw new Error(`Unsupported reference '${reference}'.`);
  return `components["schemas"][${JSON.stringify(reference.slice(prefix.length))}]`;
}

function parenthesize(type: string): string {
  return type.includes(" | ") || type.includes(" & ") ? `(${type})` : type;
}

export function compareNames(left: string, right: string): number {
  return left.localeCompare(right, "en", { numeric: true });
}

export function indent(depth: number): string {
  return indentation.repeat(depth);
}
