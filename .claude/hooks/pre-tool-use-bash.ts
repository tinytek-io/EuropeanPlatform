import { readBashCommand } from "./hook-input.ts";
import { readInvocations } from "./shell-commands.ts";

// Pre-tool-use hook for Bash commands.
// Blocks a change of directory and direct dotnet/npm/playwright invocations, and points at the developer CLI skills.
// It looks at the commands the shell would run, so the same words in a quoted argument are not a command.
// Run `node --test .claude/hooks/tests/pre-tool-use-bash.test.ts` after changing this file.

const skillOfCommand: [string, string][] = [
  ["dotnet build", "build"],
  ["dotnet test", "test"],
  ["dotnet format", "format"],
  ["npm run format", "format"],
  ["npm test", "test"],
  ["npm run build", "build"],
  ["npx playwright test", "e2e"]
];

function findRejection(command: string): string | undefined {
  const invocations = readInvocations(command);
  // A change of directory in a subshell or in a script of another shell ends with it, so only one that lasts counts
  if (invocations.some(({ executable, persists }) => executable === "cd" && persists)) {
    return "❌ Do not change directory. Use --project flags or relative paths from the repo root.";
  }
  const commandLines = invocations.map(({ executable, invocationArguments }) => [executable, ...invocationArguments].join(" "));
  const skill = skillOfCommand.find(([direct]) => commandLines.some((commandLine) => commandLine.startsWith(direct)))?.[1];
  return skill === undefined ? undefined : `❌ Use the **${skill}** skill (\`dotnet run --project developer-cli -- ${skill} --quiet\`)`;
}

const rejection = findRejection(readBashCommand() ?? "");
if (rejection !== undefined) {
  console.error(rejection);
  process.exit(2);
}
