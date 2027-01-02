import assert from "node:assert/strict";
import { describe, test } from "node:test";
import { bashInput, runHook } from "./run-hook.ts";

// Run with `node --test .claude/hooks/tests/pre-tool-use-bash.test.ts`
const changeDirectory = "❌ Do not change directory. Use --project flags or relative paths from the repo root.\n";
const useSkill = (skill: string) => `❌ Use the **${skill}** skill (\`dotnet run --project developer-cli -- ${skill} --quiet\`)\n`;

const rejected: [string, string][] = [
  ["cd application", changeDirectory],
  ["ls && cd application", changeDirectory],
  ["ls;cd application", changeDirectory],
  ["ls; cd application", changeDirectory],
  ["cd application && dotnet build", changeDirectory],
  ["dotnet build", useSkill("build")],
  ["dotnet build application/Main.slnx --no-restore", useSkill("build")],
  ["dotnet test", useSkill("test")],
  ["dotnet format --verify-no-changes", useSkill("format")],
  ["npm run format", useSkill("format")],
  ["npm test", useSkill("test")],
  ["npm run build", useSkill("build")],
  ["npx playwright test", useSkill("e2e")],
  ["git status && dotnet test", useSkill("test")],
  [`echo "done" && dotnet build`, useSkill("build")],
  [`git commit -m "Add a feature" && npm test`, useSkill("test")],
  [`echo "start"; cd application`, changeDirectory],
  ["ls\ncd application", changeDirectory],
  ["ls || cd application", changeDirectory],
  ["eval 'cd application'", changeDirectory],
  ["builtin cd application", changeDirectory],
  [`bash -lc "dotnet build"`, useSkill("build")],
  ["timeout 600 dotnet test --no-build", useSkill("test")],
  ["CI=1 /usr/local/share/dotnet/dotnet format", useSkill("format")],
  ["echo $(npm test)", useSkill("test")],
  ["npm run build:production", useSkill("build")],
  ['echo "${UNSET:-$(dotnet build)}"', useSkill("build")],
  ["echo ${UNSET:-`npm test`}", useSkill("test")],
  ["bash -c $'echo ok\\ndotnet build'", useSkill("build")],
  ["command -- cd application", changeDirectory],
  ["command -p cd application", changeDirectory],
  ["{ cd application; }", changeDirectory],
  ["if true; then cd application; fi", changeDirectory]
];

const allowed = [
  "command -v cd",
  "command -V dotnet build",
  "{ cd application; } | cat",
  "{ cd application; } & wait",
  "ls | { cd application; ls; }",
  "{ { cd application; }; ls; } | cat",
  "if true; then cd application; fi | cat",
  "ls | while read line; do cd application; done",
  "for name in a b; do cd application; done &",
  "ls -la",
  "dotnet run --project developer-cli -- build --quiet",
  "dotnet run --project developer-cli -- test --no-build --quiet",
  "git -C application status",
  "npm run dev",
  "abcd application",
  `echo "a quoted argument"`,
  `git commit -m "Fix dotnet build failure"`,
  `echo "example; cd application"`,
  `gh issue comment 5 --body "Run npm test and npx playwright test first"`,
  "cat <<'EOF'\ncd application && dotnet test\nEOF",
  "(cd application && ls)",
  `bash -c "cd application && ls"`,
  "ls $(cd application && pwd)"
];

describe("Before a Bash command", () => {
  for (const [command, message] of rejected) {
    test(`rejects ${command}`, () => assert.deepEqual(runHook("pre-tool-use-bash", bashInput(command)), { status: 2, stdout: "", stderr: message }));
  }

  for (const command of allowed) {
    test(`allows ${command}`, () => assert.deepEqual(runHook("pre-tool-use-bash", bashInput(command)), { status: 0, stdout: "", stderr: "" }));
  }

  test("allows input that is not JSON", () => assert.deepEqual(runHook("pre-tool-use-bash", "dotnet build"), { status: 0, stdout: "", stderr: "" }));

  test("allows input without a command", () => assert.deepEqual(runHook("pre-tool-use-bash", { tool_name: "Bash" }), { status: 0, stdout: "", stderr: "" }));
});
