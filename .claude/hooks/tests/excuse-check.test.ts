import assert from "node:assert/strict";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, describe, test } from "node:test";
import { runHook } from "./run-hook.ts";

// Run with `node --test .claude/hooks/tests/excuse-check.test.ts`. Covers both hooks that look for the banned phrase:
// the one before a tool call and the one when the agent stops.
const reminder = `REMINDER: that phrase is not an accepted excuse.

Main is always clean -- CI enforces this. Any failure on the branch was introduced by us and must be fixed before any approval, handoff, or commit. The Boy Scout Rule applies: leave the code in a better state than you found it.

Pull the andon cord: stop and fix the failure. If it is outside your scope and you are in multi-agent mode, escalate to the team lead. Never approve, hand off, or commit with known failures.`;

describe("Before any tool", () => {
  const context = `${JSON.stringify({ hookSpecificOutput: { hookEventName: "PreToolUse", additionalContext: reminder } }, null, 2)}\n`;
  const reminded = { status: 0, stdout: context, stderr: "" };
  const silent = { status: 0, stdout: "", stderr: "" };

  test("adds the reminder when a value of the tool input holds the phrase", () => {
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_name: "Write", tool_input: { file_path: "notes.md", content: "It is a pre-existing failure." } }), reminded);
  });

  test("finds the phrase in any case, without the hyphen and in a nested value", () => {
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_input: { edits: [{ text: ["fine", "A Preexisting problem"] }] } }), reminded);
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_input: "PRE-EXISTING" }), reminded);
  });

  test("is silent when the tool input does not hold the phrase", () => {
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_name: "Write", tool_input: { content: "An existing file, changed before the release." } }), silent);
  });

  test("is silent when the phrase is outside the tool input, or only the name of a field", () => {
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_name: "pre-existing", tool_input: { "pre-existing": 1 } }), silent);
  });

  test("is silent without a tool input and for input that is not JSON", () => {
    assert.deepEqual(runHook("pre-tool-use-excuse-check", { tool_name: "Read" }), silent);
    assert.deepEqual(runHook("pre-tool-use-excuse-check", "pre-existing"), silent);
  });
});

describe("When the agent stops", () => {
  const directory = mkdtempSync(join(tmpdir(), "stop-excuse-check-"));
  after(() => rmSync(directory, { recursive: true, force: true }));

  let transcripts = 0;
  const assistant = (...content: unknown[]) => ({ type: "assistant", message: { content } });
  const user = (text: string) => ({ type: "user", message: { content: text } });
  const runWith = (lines: unknown[]) => {
    const path = join(directory, `transcript-${transcripts++}.jsonl`);
    writeFileSync(path, lines.map((line) => (typeof line === "string" ? line : JSON.stringify(line))).join("\n") + "\n");
    return runHook("stop-excuse-check", { transcript_path: path });
  };
  const blocked = { status: 2, stdout: "", stderr: `${reminder}\n` };
  const silent = { status: 0, stdout: "", stderr: "" };

  test("blocks when the text of the last assistant turn holds the phrase", () => {
    assert.deepEqual(runWith([user("Why does it fail?"), assistant({ type: "text", text: "That is a pre-existing failure." })]), blocked);
  });

  test("blocks when the thinking of the last assistant turn holds the phrase, in any case and without the hyphen", () => {
    assert.deepEqual(runWith([assistant({ type: "thinking", thinking: "Probably Preexisting." }, { type: "tool_use", name: "Read" })]), blocked);
  });

  test("blocks when the phrase is on a later line of the turn", () => {
    assert.deepEqual(runWith([assistant({ type: "text", text: "The build fails.\nIt is a pre-existing failure." })]), blocked);
  });

  test("looks past the lines after the last assistant turn, and past lines that are not JSON", () => {
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), user("Thanks"), "not json", { type: "system" }]), blocked);
  });

  test("is silent when only an earlier assistant turn holds the phrase", () => {
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), assistant({ type: "text", text: "Fixed it." })]), silent);
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), assistant({ type: "tool_use", name: "Read" })]), silent);
  });

  test("is silent when only a user turn holds the phrase", () => {
    assert.deepEqual(runWith([assistant({ type: "text", text: "Done." }), user("Is it pre-existing?")]), silent);
  });

  test("reads the last fifty lines only", () => {
    const later = Array.from({ length: 50 }, () => user("More"));
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), ...later]), silent);
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), ...later.slice(1)]), blocked);
  });

  test("finds the last assistant turn at the end of a transcript of several megabytes", () => {
    const toolResult = { type: "user", message: { content: "x".repeat(200_000) } };
    const long = Array.from({ length: 30 }, () => toolResult);
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), ...long, assistant({ type: "text", text: "Fixed it. Ærø." }), toolResult]), silent);
    assert.deepEqual(runWith([...long, assistant({ type: "text", text: "A pre-existing failure. Ærø." }), ...long]), blocked);
    assert.deepEqual(runWith([assistant({ type: "text", text: "A pre-existing failure." }), ...long, ...long]), silent);
  });

  test("is silent without a transcript, for a transcript that does not exist and for input that is not JSON", () => {
    assert.deepEqual(runHook("stop-excuse-check", {}), silent);
    assert.deepEqual(runHook("stop-excuse-check", { transcript_path: join(directory, "missing.jsonl") }), silent);
    assert.deepEqual(runHook("stop-excuse-check", "pre-existing"), silent);
  });
});
