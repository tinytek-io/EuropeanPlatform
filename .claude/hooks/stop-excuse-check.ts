import { closeSync, fstatSync, openSync, readSync } from "node:fs";
import { excusePattern, excuseReminder } from "./excuse.ts";
import { readHookInput } from "./hook-input.ts";

// Stop hook.
// Scans the last assistant turn of the transcript for the banned excuse phrase. If it is there, the agent gets a
// reminder and does not stop yet.
// Run `node --test .claude/hooks/tests/excuse-check.test.ts` after changing this file.

const linesToRead = 50;

const chunkSize = 64 * 1024;
const lineFeed = 0x0a;

// Reads the file backwards in chunks until it has the last lines, so that a long transcript is not read as a whole
function readLastLines(path: string): string[] {
  try {
    const file = openSync(path, "r");
    try {
      let start = fstatSync(file).size;
      const chunks: Buffer[] = [];
      let lineFeeds = 0;
      // One line feed more than the lines to read, so that the first of them is complete
      while (start > 0 && lineFeeds <= linesToRead) {
        const length = Math.min(chunkSize, start);
        const chunk = Buffer.alloc(length);
        start -= length;
        readSync(file, chunk, 0, length, start);
        for (const byte of chunk) if (byte === lineFeed) lineFeeds++;
        chunks.unshift(chunk);
      }
      return Buffer.concat(chunks).toString("utf8").trimEnd().split("\n").slice(-linesToRead);
    } finally {
      closeSync(file);
    }
  } catch {
    return [];
  }
}

// The text and the thinking of an assistant turn, or undefined when the line is not one
function assistantText(line: string): string | undefined {
  try {
    const entry = JSON.parse(line);
    if (entry?.type !== "assistant") return undefined;
    const content: unknown = entry.message?.content;
    const parts = Array.isArray(content) ? content : [];
    return parts.map((part) => part?.text || part?.thinking || "").join(" ");
  } catch {
    return undefined;
  }
}

const transcriptPath = readHookInput().transcript_path;
const lastLines = typeof transcriptPath === "string" ? readLastLines(transcriptPath) : [];
const lastAssistantText = lastLines.map(assistantText).findLast((text) => text !== undefined);

if (lastAssistantText !== undefined && excusePattern.test(lastAssistantText)) {
  console.error(excuseReminder);
  process.exit(2);
}
