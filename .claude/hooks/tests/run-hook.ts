import { spawnSync } from "node:child_process";
import { join } from "node:path";

// Runs a hook the way the agent harness does: the input as JSON on standard input, the result as exit code and output
export function runHook(name: string, input: unknown, environment: Record<string, string> = {}): { status: number | null; stdout: string; stderr: string } {
  const result = spawnSync(process.execPath, [join(import.meta.dirname, "..", `${name}.ts`)], {
    input: typeof input === "string" ? input : JSON.stringify(input),
    encoding: "utf8",
    env: { ...process.env, ...environment }
  });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

export const bashInput = (command: string) => ({ tool_name: "Bash", tool_input: { command, description: "A command" } });
