import { readFileSync } from "node:fs";

// Summarizes an Rspack trace written with RSPACK_TRACE_LAYER=logger: one JSON object per line, one line per
// closed span. Spans nest, so the times in one table overlap and must not be added up.

type Span = {
  name?: string | null;
  "perfetto.process_name"?: string;
  "perfetto.track_name"?: string;
  "module.resource"?: string;
};

type TraceEvent = {
  target?: string;
  fields?: { "time.busy"?: string };
  span?: Span;
};

type Total = { count: number; milliseconds: number; slowest: number };

const millisecondsPerUnit: Record<string, number> = { s: 1000, ms: 1, µs: 0.001, ns: 0.000001 };
const rowsPerTable = 15;

function toMilliseconds(duration: string): number {
  const match = /^([\d.]+)(ms|µs|s|ns)$/.exec(duration);
  return match ? Number.parseFloat(match[1]) * millisecondsPerUnit[match[2]] : 0;
}

function readEvents(path: string): TraceEvent[] {
  const events: TraceEvent[] = [];
  for (const line of readFileSync(path, "utf8").split("\n")) {
    if (line.trim() === "") continue;
    try {
      events.push(JSON.parse(line));
    } catch {
      // A build that crashed can leave a half-written last line.
    }
  }
  return events;
}

function add(totals: Map<string, Total>, name: string, milliseconds: number): void {
  const total = totals.get(name) ?? { count: 0, milliseconds: 0, slowest: 0 };
  total.count++;
  total.milliseconds += milliseconds;
  total.slowest = Math.max(total.slowest, milliseconds);
  totals.set(name, total);
}

function print(title: string, totals: Map<string, Total>): void {
  const rows = [...totals].sort(([, a], [, b]) => b.milliseconds - a.milliseconds).slice(0, rowsPerTable);
  console.log(`\n${title}`);
  console.log(`${"total ms".padStart(10)} ${"count".padStart(7)} ${"slowest ms".padStart(11)}  name`);
  for (const [name, total] of rows) {
    const cells = [
      total.milliseconds.toFixed(1).padStart(10),
      String(total.count).padStart(7),
      total.slowest.toFixed(1).padStart(11)
    ];
    console.log(`${cells.join(" ")}  ${name}`);
  }
}

const [, , path] = process.argv;
if (!path) {
  console.error("Usage: node analyzeTrace.ts <trace.json>");
  process.exit(1);
}

const phases = new Map<string, Total>();
const plugins = new Map<string, Total>();
const loaders = new Map<string, Total>();
const modules = new Map<string, Total>();

const events = readEvents(path);
for (const event of events) {
  const busy = event.fields?.["time.busy"];
  const span = event.span;
  if (!busy || !span?.name) continue;

  const milliseconds = toMilliseconds(busy);
  const category = span["perfetto.process_name"];
  if (category === "Plugin Analysis") add(plugins, span["perfetto.track_name"] ?? span.name, milliseconds);
  else if (category === "Loader Analysis" || event.target === "javascript") add(loaders, span.name, milliseconds);
  else if (category === "Rspack Build Detail") add(modules, span["module.resource"] ?? span.name, milliseconds);
  else add(phases, span.name, milliseconds);
}

console.log(`${events.length} spans in ${path}`);
print("Compiler phases", phases);
print("Plugins", plugins);
print("Loaders", loaders);
print("Modules", modules);
