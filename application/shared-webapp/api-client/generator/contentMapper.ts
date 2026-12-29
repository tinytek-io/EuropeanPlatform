#!/usr/bin/env node
// The TypeScript content mapper for OpenAPI documents. The compiler starts this process and asks it, in JSON-RPC
// messages over standard input and output, for the types of each document a project imports.
import { generateApiTypes } from "./generateApiTypes.ts";

type Request = { id: number | string; method: string; params: { content: string } };

const headerEnd = "\r\n\r\n";
let received = Buffer.alloc(0);

process.stdin.on("data", (chunk: Buffer) => {
  received = Buffer.concat([received, chunk]);
  for (let message = takeMessage(); message !== undefined; message = takeMessage()) {
    send(answer(JSON.parse(message)));
  }
});

function takeMessage(): string | undefined {
  const headerLength = received.indexOf(headerEnd);
  if (headerLength === -1) return undefined;
  const contentLength = Number(/content-length: *(\d+)/i.exec(received.toString("ascii", 0, headerLength))?.[1]);
  const start = headerLength + headerEnd.length;
  if (received.length < start + contentLength) return undefined;
  const message = received.toString("utf8", start, start + contentLength);
  received = received.subarray(start + contentLength);
  return message;
}

function answer(request: Request): object {
  const reply = { jsonrpc: "2.0", id: request.id };
  switch (request.method) {
    case "initialize":
      return { ...reply, result: { positionEncoding: "utf-16", diagnosticSource: "openapi" } };
    case "openProject":
      return { ...reply, result: {} };
    case "closeProject":
      return { ...reply, result: null };
    case "transform":
      return { ...reply, ...transform(request.params.content) };
    default:
      return { ...reply, error: { code: -32601, message: `The method '${request.method}' is not supported.` } };
  }
}

function transform(content: string): object {
  try {
    return { result: { text: generateApiTypes(JSON.parse(content)), extension: ".ts" } };
  } catch (error) {
    // The document is replaced with an empty module, and the reason is reported at its first character.
    const messageText = error instanceof Error ? error.message : String(error);
    return {
      result: { text: "export {};", extension: ".ts", diagnostics: [{ messageText, start: 0, length: 1, code: 1 }] }
    };
  }
}

function send(message: object): void {
  const content = JSON.stringify(message);
  process.stdout.write(`Content-Length: ${Buffer.byteLength(content)}${headerEnd}${content}`);
}
