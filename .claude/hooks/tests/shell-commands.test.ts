import assert from "node:assert/strict";
import { describe, test } from "node:test";
import { readInvocations, splitCommands } from "../shell-commands.ts";

// Run with `node --test .claude/hooks/tests/shell-commands.test.ts`
describe("Splitting a command line", () => {
  test("keeps a quoted argument together and removes the quotes", () => {
    assert.deepEqual(splitCommands(`gh issue create --title 'A; B' --body "two words"`), [["gh", "issue", "create", "--title", "A; B", "--body", "two words"]]);
  });

  test("makes a command substitution a command of its own", () => {
    assert.deepEqual(splitCommands('echo "$(gh issue view 1)" done'), [["gh", "issue", "view", "1"], ["echo", "SUBSTITUTION", "done"]]);
  });

  test("leaves a redirection and its target out of the arguments", () => {
    assert.deepEqual(splitCommands("gh>log issue list 2>&1 >> 'a file' --limit 5"), [["gh", "issue", "list", "--limit", "5"]]);
  });

  test("reads the substitutions of a here-document without a quoted delimiter", () => {
    assert.deepEqual(splitCommands("cat <<EOF\ntext $(git status)\nEOF"), [["cat"], ["git", "status"]]);
  });

  test("skips the body of a here-document", () => {
    assert.deepEqual(splitCommands("cat > file <<'EOF'\nit's text\nEOF\ngit status"), [["cat"], ["git", "status"]]);
  });

  test("reads the substitutions of a parameter expansion", () => {
    assert.deepEqual(splitCommands('echo "${A:-$(git status)}" ${B:-${C:-`git log`}} ${D:-\'}\'}'), [["git", "status"], ["git", "log"], ["echo", "EXPANSION", "EXPANSION", "EXPANSION"]]);
  });

  test("decodes the escapes of an ANSI-C quoted string", () => {
    assert.deepEqual(splitCommands("echo $'a\\nb' $'it\\'s' $'\\x41\\101\\u0041\\t\\\\'"), [["echo", "a\nb", "it's", "AAA\t\\"]]);
  });
});

describe("Reading the commands of a command line", () => {
  const executables = (text: string) => readInvocations(text).map(({ executable, persists }) => `${executable}${persists ? "" : " (own process)"}`);

  test("names the executable without its path, its wrappers and the assignments in front of it", () => {
    assert.deepEqual(readInvocations("CI=1 timeout 60 /usr/bin/env dotnet build --no-restore"), [
      { executable: "dotnet", invocationArguments: ["build", "--no-restore"], persists: true }
    ]);
  });

  test("does not take the text of an argument for a command", () => {
    assert.deepEqual(executables(`git commit -m "Fix dotnet build; cd application"`), ["git"]);
  });

  test("reads the script of a shell and of eval", () => {
    assert.deepEqual(executables(`bash -lc "cd application && ls"; eval 'cd application'`), ["bash", "cd (own process)", "ls (own process)", "eval", "cd"]);
  });

  test("marks the commands of a subshell, a substitution, a pipeline and the background", () => {
    assert.deepEqual(executables("(cd application && ls); echo $(pwd); cd application | cat; cd application & cd application"), [
      "cd (own process)",
      "ls (own process)",
      "pwd (own process)",
      "echo",
      "cd (own process)",
      "cat (own process)",
      "cd (own process)",
      "cd"
    ]);
  });

  test("marks the commands of a group or a block in a pipeline or in the background", () => {
    assert.deepEqual(executables("{ cd a; } | cat; { cd b; } & { cd c; }; ls | if true; then cd d; fi; while true; do cd e; done"), [
      "cd (own process)",
      "} (own process)",
      "cat (own process)",
      "cd (own process)",
      "} (own process)",
      "cd",
      "}",
      "ls (own process)",
      "true (own process)",
      "cd (own process)",
      "fi (own process)",
      "true",
      "cd",
      "done"
    ]);
  });

  test("does not take the name that command looks up for a command, and stops reading options at --", () => {
    assert.deepEqual(executables("command -v cd; command -V dotnet; command -- cd application; env -- dotnet build"), ["command", "command", "cd", "dotnet"]);
  });
});
