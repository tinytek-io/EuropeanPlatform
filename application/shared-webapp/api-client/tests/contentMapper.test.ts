import { expect, test } from "@rstest/core";
import { spawn } from "node:child_process";

type Reply = { id: number; result?: { text: string; extension: string; diagnostics?: { messageText: string }[] } };

function frame(id: number, method: string, params: object): string {
  const content = JSON.stringify({ jsonrpc: "2.0", id, method, params });
  return `Content-Length: ${Buffer.byteLength(content)}\r\n\r\n${content}`;
}

// Starts the mapper as the compiler does, sends it the requests, and reads the answers until it has one for each.
function ask(requests: string[]): Promise<Reply[]> {
  const mapper = spawn("node", ["generator/contentMapper.ts"]);
  return new Promise((resolve) => {
    let received = "";
    mapper.stdout.on("data", (chunk: Buffer) => {
      received += chunk.toString("utf8");
      const replies = received.split(/Content-Length: \d+\r\n\r\n/).slice(1);
      if (replies.length < requests.length) return;
      mapper.kill();
      resolve(replies.map((reply) => JSON.parse(reply)));
    });
    mapper.stdin.write(requests.join(""));
  });
}

test("the mapper answers the compiler with the types of an OpenAPI document", async () => {
  const content = JSON.stringify({
    openapi: "3.0.0",
    components: { schemas: { UserRole: { type: "string", enum: ["Member", "Owner"] } } }
  });

  const [initialized, opened, transformed, closed] = await ask([
    frame(1, "initialize", { positionEncodings: ["utf-8", "utf-16"] }),
    frame(2, "openProject", { configFileName: "", projectHandle: "project", compilerOptions: {} }),
    frame(3, "transform", { fileName: "/account.openapi.jsonc", content, projectHandle: "project" }),
    frame(4, "closeProject", { projectHandle: "project" })
  ]);

  expect(initialized?.result).toEqual({ positionEncoding: "utf-16", diagnosticSource: "openapi" });
  expect(opened?.result).toEqual({});
  expect(transformed?.result?.extension).toBe(".ts");
  expect(transformed?.result?.text).toContain("export enum UserRole {");
  expect(closed?.result).toBeNull();
});

test("a document the generator cannot read is reported to the compiler as an error in that document", async () => {
  const [transformed] = await ask([
    frame(1, "transform", { fileName: "/account.openapi.jsonc", content: "not a document", projectHandle: "project" })
  ]);

  expect(transformed?.result?.text).toBe("export {};");
  expect(transformed?.result?.diagnostics).toHaveLength(1);
});
