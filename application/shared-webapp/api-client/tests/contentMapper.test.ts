import { expect, test } from "@rstest/core";
import { spawn } from "node:child_process";

type Diagnostic = { messageText: string; start: number; length: number };
type Reply = {
  id: number | null;
  result?: { text: string; extension: string; diagnostics?: Diagnostic[] };
  error?: { code: number; message: string };
};

function frame(id: number | undefined, method: string, params: object): string {
  const content = JSON.stringify({ jsonrpc: "2.0", id, method, params });
  return `Content-Length: ${Buffer.byteLength(content)}\r\n\r\n${content}`;
}

// Reads the complete messages out of what the mapper has written so far.
function readReplies(received: Buffer): Reply[] {
  const replies: Reply[] = [];
  let rest = received;
  for (;;) {
    const headerLength = rest.indexOf("\r\n\r\n");
    if (headerLength === -1) return replies;
    const contentLength = Number(/Content-Length: (\d+)/.exec(rest.toString("ascii", 0, headerLength))?.[1]);
    const start = headerLength + 4;
    if (rest.length < start + contentLength) return replies;
    replies.push(JSON.parse(rest.toString("utf8", start, start + contentLength)));
    rest = rest.subarray(start + contentLength);
  }
}

// Starts the mapper as the compiler does, writes it the chunks one at a time, and reads the answers until it has
// as many as expected. A mapper that stops before that fails the test with what it wrote as its error.
function ask(chunks: (string | Buffer)[], expectedReplies = chunks.length): Promise<Reply[]> {
  const mapper = spawn("node", ["generator/contentMapper.ts"]);
  return new Promise((resolve, reject) => {
    let received = Buffer.alloc(0);
    let errors = "";
    mapper.stderr.on("data", (chunk: Buffer) => {
      errors += chunk.toString("utf8");
    });
    mapper.on("exit", () => reject(new Error(`The mapper stopped before it had answered. ${errors}`)));
    mapper.stdout.on("data", (chunk: Buffer) => {
      received = Buffer.concat([received, chunk]);
      const replies = readReplies(received);
      if (replies.length < expectedReplies) return;
      mapper.removeAllListeners("exit");
      mapper.kill();
      resolve(replies);
    });
    const writeNext = (index: number) => {
      if (index === chunks.length) return;
      mapper.stdin.write(chunks[index], () => setTimeout(() => writeNext(index + 1), 20));
    };
    writeNext(0);
  });
}

const transformOf = (id: number, content: string) =>
  frame(id, "transform", { fileName: "/account.openapi.jsonc", content, projectHandle: "project" });

test("the mapper answers the compiler with the types of an OpenAPI document", async () => {
  const content = JSON.stringify({
    openapi: "3.0.0",
    components: { schemas: { UserRole: { type: "string", enum: ["Member", "Owner"] } } }
  });

  const [initialized, opened, transformed, closed] = await ask([
    frame(1, "initialize", { positionEncodings: ["utf-8", "utf-16"] }),
    frame(2, "openProject", { configFileName: "", projectHandle: "project", compilerOptions: {} }),
    transformOf(3, content),
    frame(4, "closeProject", { projectHandle: "project" })
  ]);

  expect(initialized?.result).toEqual({ positionEncoding: "utf-16", diagnosticSource: "openapi" });
  expect(opened?.result).toEqual({});
  expect(transformed?.result?.extension).toBe(".ts");
  expect(transformed?.result?.text).toContain("export enum UserRole {");
  expect(closed?.result).toBeNull();
});

test("a document the generator cannot read is reported to the compiler as an error in that document", async () => {
  const [transformed] = await ask([transformOf(1, "not a document")]);

  expect(transformed?.result?.text).toBe("export {};");
  expect(transformed?.result?.diagnostics).toHaveLength(1);
});

test("an empty document is reported without pointing past its end, which the compiler would reject", async () => {
  const [transformed] = await ask([transformOf(1, "")]);

  expect(transformed?.result?.diagnostics).toEqual([
    { messageText: "The OpenAPI document is empty.", start: 0, length: 0, code: 1 }
  ]);
});

test("a request that arrives in pieces, even in the middle of a character, is answered once it is complete", async () => {
  const schemas = { Søgning: { type: "object", properties: {} } };
  const request = Buffer.from(transformOf(1, JSON.stringify({ openapi: "3.0.0", components: { schemas } })));
  const middleOfCharacter = request.indexOf("ø") + 1;

  const [transformed] = await ask(
    [request.subarray(0, 10), request.subarray(10, middleOfCharacter), request.subarray(middleOfCharacter)],
    1
  );

  expect(transformed?.result?.text).toContain('"Søgning": Record<string, never>;');
});

test("a method the mapper does not know is answered with an error, and a notification is not answered", async () => {
  const replies = await ask(
    [frame(1, "rename", {}), frame(undefined, "cancel", {}), frame(2, "closeProject", { projectHandle: "project" })],
    2
  );

  expect(replies[0]).toEqual({
    jsonrpc: "2.0",
    id: 1,
    error: { code: -32601, message: "The method 'rename' is not supported." }
  });
  expect(replies[1]).toEqual({ jsonrpc: "2.0", id: 2, result: null });
});

test("a message that cannot be read is answered with an error, and the mapper keeps answering", async () => {
  const unreadable = "Content-Length: 5\r\n\r\n{oops";
  const withoutLength = "Content-Type: application/json\r\n\r\n";

  const replies = await ask([unreadable, withoutLength, frame(3, "closeProject", { projectHandle: "project" })]);

  expect(replies[0]?.error?.code).toBe(-32700);
  expect(replies[0]?.id).toBeNull();
  expect(replies[1]?.error?.code).toBe(-32700);
  expect(replies[2]).toEqual({ jsonrpc: "2.0", id: 3, result: null });
});

test("a transform request without a document is answered with an error", async () => {
  const [reply] = await ask([frame(1, "transform", { fileName: "/account.openapi.jsonc" })]);

  expect(reply?.id).toBe(1);
  expect(reply?.error?.code).toBe(-32602);
});
