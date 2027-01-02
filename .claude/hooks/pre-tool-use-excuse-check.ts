import { excusePattern, excuseReminder } from "./excuse.ts";
import { readHookInput } from "./hook-input.ts";

// Pre-tool-use hook for every tool.
// If a value of the tool input holds the banned excuse phrase, it adds a reminder for the agent. The tool call still
// proceeds.
// Run `node --test .claude/hooks/tests/excuse-check.test.ts` after changing this file.

// Every string value in a JSON value, however deep; the names of fields are not values
function stringsIn(value: unknown): string[] {
  if (typeof value === "string") return [value];
  if (typeof value !== "object" || value === null) return [];
  return Object.values(value).flatMap(stringsIn);
}

if (stringsIn(readHookInput().tool_input).some((text) => excusePattern.test(text))) {
  console.log(JSON.stringify({ hookSpecificOutput: { hookEventName: "PreToolUse", additionalContext: excuseReminder } }, null, 2));
}
