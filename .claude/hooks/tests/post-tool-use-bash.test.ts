import assert from "node:assert/strict";
import { describe, test } from "node:test";
import { bashInput, runHook } from "./run-hook.ts";

// Run with `node --test .claude/hooks/tests/post-tool-use-bash.test.ts`
const reminder =
  "⚠️ CRITICAL: NEVER proactively commit or suggest committing. Changes MUST always be reviewed BEFORE committing. Only commit when explicitly instructed to.\n";

describe("After a Bash command", () => {
  const commits = [
    "git commit -m x",
    "git add file && git commit --amend --no-edit",
    `git add "a file" && git commit -m "Add a file"`,
    "git -C application commit -m x",
    "git -c user.name=x commit -m x",
    `bash -c "git commit -m x"`,
    'echo "${UNSET:-$(git commit -m x)}"',
    "bash -c $'echo ok\\ngit commit -m x'"
  ];
  const others = ["git status", "git log --oneline", "ls", `echo "git commit"`, `git log --grep "git commit"`, "git commit-graph write", "git -C commit status", "command -v git commit"];

  for (const command of commits) {
    test(`reminds after ${command}`, () => assert.deepEqual(runHook("post-tool-use-bash", bashInput(command)), { status: 0, stdout: "", stderr: reminder }));
  }

  for (const command of others) {
    test(`is silent after ${command}`, () => assert.deepEqual(runHook("post-tool-use-bash", bashInput(command)), { status: 0, stdout: "", stderr: "" }));
  }

  test("is silent for input that is not JSON", () => assert.deepEqual(runHook("post-tool-use-bash", "git commit"), { status: 0, stdout: "", stderr: "" }));
});
