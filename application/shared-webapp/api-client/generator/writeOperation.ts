// Writes one operation of the `operations` type: its parameters by location, its request body and its responses.
import type { Content, GenerationContext, NamedOperation, Parameter } from "./openApiDocument.ts";

import { compareNames, identifierPattern, indent, writeType } from "./writeSchema.ts";

const parameterLocations = ["query", "header", "path", "cookie"];

export function writeOperation(operation: NamedOperation, context: GenerationContext): string[] {
  rejectUnsupported(operation);
  const name = identifierPattern.test(operation.operationId)
    ? operation.operationId
    : JSON.stringify(operation.operationId);
  const lines = [`${indent(1)}${name}: {`, `${indent(2)}parameters: {`];

  for (const location of parameterLocations) {
    // A document can list one parameter twice in the same location; it is one member.
    const byName = new Map<string, Parameter>();
    for (const parameter of operation.parameters ?? []) {
      if (parameter.in === location) byName.set(parameter.name, parameter);
    }
    const parameters = [...byName.values()].sort((left, right) => compareNames(left.name, right.name));
    if (parameters.length === 0) {
      lines.push(`${indent(3)}${location}?: never;`);
      continue;
    }
    const isLocationRequired = parameters.some((parameter) => parameter.required === true);
    lines.push(`${indent(3)}${location}${isLocationRequired ? "" : "?"}: {`);
    for (const parameter of parameters) {
      const key = identifierPattern.test(parameter.name) ? parameter.name : JSON.stringify(parameter.name);
      const type = writeType(parameter.schema ?? {}, 4, context);
      lines.push(`${indent(4)}${key}${parameter.required === true ? "" : "?"}: ${type};`);
    }
    lines.push(`${indent(3)}};`);
  }
  lines.push(`${indent(2)}};`);

  if (operation.requestBody === undefined) {
    lines.push(`${indent(2)}requestBody?: never;`);
  } else {
    lines.push(`${indent(2)}requestBody${operation.requestBody.required === true ? "" : "?"}: {`);
    lines.push(...writeContent(operation.requestBody.content, 3, context));
    lines.push(`${indent(2)}};`);
  }

  lines.push(`${indent(2)}responses: {`);
  for (const [statusCode, response] of Object.entries(operation.responses ?? {})) {
    lines.push(`${indent(3)}${/^\d+$/.test(statusCode) ? statusCode : JSON.stringify(statusCode)}: {`);
    lines.push(`${indent(4)}headers: {`, `${indent(5)}[name: string]: unknown;`, `${indent(4)}};`);
    if (response.content === undefined) {
      lines.push(`${indent(4)}content?: never;`);
    } else {
      lines.push(...writeContent(response.content, 4, context));
    }
    lines.push(`${indent(3)}};`);
  }
  lines.push(`${indent(2)}};`, `${indent(1)}};`);
  return lines;
}

// Parameters, request bodies and responses must be written out in the operation. One that points elsewhere, or a
// parameter in a place the types have no member for, would be left out of the types without a word.
function rejectUnsupported(operation: NamedOperation): void {
  const name = operation.operationId;
  for (const parameter of operation.parameters ?? []) {
    if (parameter.$ref !== undefined) {
      throw new Error(`The operation '${name}' has a parameter that is a reference, which is not supported.`);
    }
    if (!parameterLocations.includes(parameter.in)) {
      throw new Error(
        `The parameter '${parameter.name}' of '${name}' is in '${parameter.in}', which is not supported.`
      );
    }
  }
  if (operation.requestBody?.$ref !== undefined) {
    throw new Error(`The operation '${name}' has a request body that is a reference, which is not supported.`);
  }
  for (const [statusCode, response] of Object.entries(operation.responses ?? {})) {
    if (response.$ref !== undefined) {
      throw new Error(`The response ${statusCode} of '${name}' is a reference, which is not supported.`);
    }
  }
}

function writeContent(content: Content, depth: number, context: GenerationContext): string[] {
  const lines = [`${indent(depth)}content: {`];
  for (const [mediaType, media] of Object.entries(content)) {
    lines.push(
      `${indent(depth + 1)}${JSON.stringify(mediaType)}: ${writeType(media.schema ?? {}, depth + 1, context)};`
    );
  }
  lines.push(`${indent(depth)}};`);
  return lines;
}
