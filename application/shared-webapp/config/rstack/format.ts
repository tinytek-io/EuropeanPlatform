import { fileURLToPath } from "node:url";

import type { FmtConfig } from "rstack";

// Paths are absolute, so formatting gives the same result from the repository root, where the editor runs it,
// and from the application folder, where the scripts run it.
const fromHere = (path: string) => fileURLToPath(import.meta.resolve(path));

export const formatConfig: FmtConfig = {
  printWidth: 120,
  trailingComma: "none",
  sortPackageJson: true,
  // Styles, pages and plain scripts are indented by four spaces, as .editorconfig says.
  overrides: [{ files: ["*.css", "*.html", "*.mjs"], options: { tabWidth: 4 } }],
  plugins: [fromHere("prettier-plugin-tailwindcss")],
  tailwindStylesheet: fromHere("../../ui/tailwind.css"),
  tailwindFunctions: ["clsx", "cva", "cn", "tv"],
  tailwindPreserveWhitespace: true,
  ignorePatterns: [
    // Backend files, which the backend tools format.
    "**/shared-kernel/**",
    "**/dotnet-tools.json",
    "**/global.json",

    "**/obj/**",
    "**/bin/**",
    "**/artifacts/**",
    "**/dist/**",
    "**/.turbo/**",
    "**/test-results/**",
    "**/*.generated.*",
    "**/translations/locale/**"
  ]
};
