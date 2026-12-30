#!/usr/bin/env node
// The TypeScript content mapper for OpenAPI documents. The compiler starts this process and asks it, in JSON-RPC
// messages over standard input and output, for the types of each document a project imports.
import { generateApiTypes } from "./generateApiTypes.ts";

type Request = { id?: number | string; method: string; params?: { content?: unknown } };
type Outcome = { result: object | null } | { error: { code: number; message: string } };

const headerEnd = "\r\n\r\n";
const parseError = -32700;
const methodNotFound = -32601;
const invalidParams = -32602;
let received = Buffer.alloc(0);

process.stdin.on("data", (chunk: Buffer) => {
  received = Buffer.concat([received, chunk]);
  for (let message = takeMessage(); message !== undefined; message = takeMessage()) {
    handle(message);
  }
});

// A message is a header that gives the length of its content in bytes, an empty line, and the content. A header
// without a length cannot be followed, so it is dropped and handled as a message that cannot be read.
function takeMessage(): string | undefined {
  const headerLength = received.indexOf(headerEnd);
  if (headerLength === -1) return undefined;
  const contentLength = Number(/content-length: *(\d+)/i.exec(received.toString("ascii", 0, headerLength))?.[1] ?? 0);
  const start = headerLength + headerEnd.length;
  if (received.length < start + contentLength) return undefined;
  const message = received.toString("utf8", start, start + contentLength);
  received = received.subarray(start + contentLength);
  return message;
}

// The compiler only tells the developer that the mapper failed, never why, when the mapper stops or stays silent.
// So every request gets an answer, and a message that cannot be read gets an error. A message without an id is a
// notification, which must not be answered.
function handle(message: string): void {
  let request: Request;
  try {
    request = JSON.parse(message);
  } catch {
    send({ jsonrpc: "2.0", id: null, error: { code: parseError, message: "The message is not valid JSON." } });
    return;
  }
  if (request.id === undefined) return;
  send({ jsonrpc: "2.0", id: request.id, ...answer(request) });
}

function answer(request: Request): Outcome {
  switch (request.method) {
    case "initialize":
      return { result: { positionEncoding: "utf-16", diagnosticSource: "openapi" } };
    case "openProject":
      return { result: {} };
    case "closeProject":
      return { result: null };
    case "transform": {
      const content = request.params?.content;
      return typeof content === "string"
        ? { result: transform(content) }
        : { error: { code: invalidParams, message: "The transform request has no content." } };
    }
    default:
      return { error: { code: methodNotFound, message: `The method '${request.method}' is not supported.` } };
  }
}

// A document that cannot be turned into types is replaced with an empty module, and the reason is reported at its
// first character. An empty document, as one that is still being written can be read, has no first character.
function transform(content: string): object {
  try {
    if (content.trim() === "") throw new Error("The OpenAPI document is empty.");
    return { text: generateApiTypes(JSON.parse(content)), extension: ".ts" };
  } catch (error) {
    const messageText = error instanceof Error ? error.message : String(error);
    const diagnostics = [{ messageText, start: 0, length: Math.min(1, content.length), code: 1 }];
    return { text: "export {};", extension: ".ts", diagnostics };
  }
}

function send(message: object): void {
  const content = JSON.stringify(message);
  process.stdout.write(`Content-Length: ${Buffer.byteLength(content)}${headerEnd}${content}`);
}
