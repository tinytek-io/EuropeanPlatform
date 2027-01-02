import { readFileSync } from "node:fs";

// The JSON a hook receives on standard input. Only the fields the hooks read are named.
export type HookInput = { tool_input?: unknown; agent_type?: unknown; transcript_path?: unknown };

// A hook that cannot read its input does nothing, so that it never blocks by mistake
export function readHookInput(): HookInput {
  try {
    const input: HookInput | null = JSON.parse(readFileSync(0, "utf8"));
    return typeof input === "object" && input !== null ? input : {};
  } catch {
    return {};
  }
}

// The command of a Bash tool call
export function readBashCommand(): string | undefined {
  const toolInput = readHookInput().tool_input;
  const command = typeof toolInput === "object" && toolInput !== null && "command" in toolInput ? toolInput.command : undefined;
  return typeof command === "string" ? command : undefined;
}
