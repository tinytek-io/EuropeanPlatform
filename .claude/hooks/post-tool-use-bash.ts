import { readBashCommand } from "./hook-input.ts";
import { readInvocations } from "./shell-commands.ts";

// Post-tool-use hook for Bash commands.
// Reminds the agent about the commit restrictions after a git commit. It never blocks.
// Run `node --test .claude/hooks/tests/post-tool-use-bash.test.ts` after changing this file.

const gitOptionsWithValue = new Set(["-C", "-c", "--git-dir", "--work-tree", "--namespace"]);

// The git command after the options of git itself, such as commit in `git -C application commit`
function gitVerb(gitArguments: string[]): string | undefined {
  let index = 0;
  while (index < gitArguments.length && gitArguments[index].startsWith("-")) index += gitOptionsWithValue.has(gitArguments[index]) ? 2 : 1;
  return gitArguments[index];
}

const commits = readInvocations(readBashCommand() ?? "").some(({ executable, invocationArguments }) => executable === "git" && gitVerb(invocationArguments) === "commit");
if (commits) {
  console.error("⚠️ CRITICAL: NEVER proactively commit or suggest committing. Changes MUST always be reviewed BEFORE committing. Only commit when explicitly instructed to.");
}
