import assert from "node:assert/strict";
import { existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { afterEach, beforeEach, describe, test } from "node:test";
import { runHook } from "./run-hook.ts";

// Run with `node --test .claude/hooks/tests/check-interrupt.test.ts`. The hook looks for signal files under the home
// directory, so every test gets a home directory of its own.
const block = (message: string) =>
  `${JSON.stringify({ decision: "block", reason: `INTERRUPT: ${message}. If you have ALREADY processed a message starting with that ID, continue your current work from there. Otherwise stop and wait for it.` })}\n`;

describe("After any tool", () => {
  let home = "";
  const signalsOf = (team: string) => join(home, ".claude", "teams", team, "signals");
  const writeSignal = (team: string, agent: string, message: string) => {
    mkdirSync(signalsOf(team), { recursive: true });
    writeFileSync(join(signalsOf(team), `${agent}.signal`), message);
  };
  const run = (input: unknown) => runHook("check-interrupt", input, { HOME: home });

  beforeEach(() => {
    home = mkdtempSync(join(tmpdir(), "check-interrupt-"));
  });
  afterEach(() => rmSync(home, { recursive: true, force: true }));

  test("blocks with the message of a signal for this agent and removes the signal", () => {
    writeSignal("alpha", "backend", "abc123 stop\nand wait\n");

    assert.deepEqual(run({ agent_type: "backend", tool_name: "Read" }), { status: 0, stdout: block("abc123 stop and wait"), stderr: "" });
    assert.deepEqual(readdirSync(signalsOf("alpha")), []);
  });

  test("keeps quotes and backslashes of the message", () => {
    writeSignal("alpha", "backend", String.raw`say "stop" in C:\temp`);

    assert.equal(run({ agent_type: "backend" }).stdout, block(String.raw`say "stop" in C:\temp`));
  });

  test("leaves a signal for another agent", () => {
    writeSignal("alpha", "frontend", "abc123 stop");

    assert.deepEqual(run({ agent_type: "backend" }), { status: 0, stdout: "", stderr: "" });
    assert.ok(existsSync(join(signalsOf("alpha"), "frontend.signal")));
  });

  test("takes one signal at a time when several teams have one", () => {
    writeSignal("alpha", "backend", "first");
    writeSignal("beta", "backend", "second");

    assert.equal(run({ agent_type: "backend" }).stdout, block("first"));
    assert.ok(existsSync(join(signalsOf("beta"), "backend.signal")));
    assert.equal(run({ agent_type: "backend" }).stdout, block("second"));
  });

  test("removes an empty signal without blocking", () => {
    writeSignal("alpha", "backend", "");

    assert.deepEqual(run({ agent_type: "backend" }), { status: 0, stdout: "", stderr: "" });
    assert.deepEqual(readdirSync(signalsOf("alpha")), []);
  });

  test("does nothing without the name of an agent", () => {
    writeSignal("alpha", "backend", "abc123 stop");

    assert.deepEqual(run({ tool_name: "Read" }), { status: 0, stdout: "", stderr: "" });
    assert.ok(existsSync(join(signalsOf("alpha"), "backend.signal")));
  });

  test("does nothing without a teams directory or with input that is not JSON", () => {
    assert.deepEqual(run({ agent_type: "backend" }), { status: 0, stdout: "", stderr: "" });
    assert.deepEqual(run("backend"), { status: 0, stdout: "", stderr: "" });
  });
});
