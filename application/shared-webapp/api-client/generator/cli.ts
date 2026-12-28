#!/usr/bin/env node
// Usage: generate-api-types <openapi-document.json> <output.d.ts>
import { readFileSync, writeFileSync } from "node:fs";

import { generateApiTypes } from "./generateApiTypes.ts";

const [documentPath, outputPath] = process.argv.slice(2);
if (documentPath === undefined || outputPath === undefined) {
  console.error("Usage: generate-api-types <openapi-document.json> <output.d.ts>");
  process.exit(1);
}

const types = generateApiTypes(JSON.parse(readFileSync(documentPath, "utf8")));
writeFileSync(outputPath, types);
