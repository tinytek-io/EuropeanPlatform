// The command runs in a process of its own, as the build runs it.
import { expect, test } from "@rstest/core";
import { execFileSync, spawnSync } from "node:child_process";
import { mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const command = join(process.cwd(), "generator", "cli.ts");

test("the command writes the types of the document it is given", () => {
  const folder = mkdtempSync(join(tmpdir(), "api-client-"));
  const documentPath = join(folder, "Api.json");
  const outputPath = join(folder, "api.generated.d.ts");
  const schemas = { UserRole: { type: "string", enum: ["Member", "Owner"] } };
  writeFileSync(documentPath, JSON.stringify({ openapi: "3.0.0", components: { schemas } }));

  execFileSync(process.execPath, [command, documentPath, outputPath]);

  expect(readFileSync(outputPath, "utf8")).toContain("export enum UserRole {");
});

test("the command explains how to call it when a path is missing, and fails", () => {
  const result = spawnSync(process.execPath, [command], { encoding: "utf8" });

  expect(result.status).toBe(1);
  expect(result.stderr).toContain("Usage: generate-api-types <openapi-document.json> <output.d.ts>");
});
