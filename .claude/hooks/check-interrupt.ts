import { readdirSync, readFileSync, renameSync, rmSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { readHookInput } from "./hook-input.ts";

// Post-tool-use hook: checks for an interrupt signal addressed to THIS agent.
// The rename is the only gate: it either claims the signal file or fails, so two processes never read the same signal.
// Run `node --test .claude/hooks/tests/check-interrupt.test.ts` after changing this file.

function readTeams(teamsDirectory: string): string[] {
  try {
    return readdirSync(teamsDirectory).sort();
  } catch {
    return [];
  }
}

// The message of the first signal for the agent, or undefined when there is none. The signal is removed.
function claimSignal(agentName: string): string | undefined {
  const teamsDirectory = join(homedir(), ".claude", "teams");
  for (const team of readTeams(teamsDirectory)) {
    const signalFile = join(teamsDirectory, team, "signals", `${agentName}.signal`);
    const claimedFile = `${signalFile}.claimed.${process.pid}`;
    try {
      renameSync(signalFile, claimedFile);
    } catch {
      continue;
    }
    const message = readFileSync(claimedFile, "utf8").replace(/\n+$/, "").replaceAll("\n", " ");
    rmSync(claimedFile, { force: true });
    if (message !== "") return message;
  }
  return undefined;
}

const agentName = readHookInput().agent_type;
const message = typeof agentName === "string" && agentName !== "" ? claimSignal(agentName) : undefined;
if (message !== undefined) {
  const reason = `INTERRUPT: ${message}. If you have ALREADY processed a message starting with that ID, continue your current work from there. Otherwise stop and wait for it.`;
  console.log(JSON.stringify({ decision: "block", reason }));
}
