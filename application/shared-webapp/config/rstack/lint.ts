import { type ESLintPlugin, globalIgnores, type RslintConfig } from "rstack/lint";

import { baselineRules } from "./baseline.ts";
import { correctness } from "./correctness.ts";
import { dateFormatting } from "./dateFormatting.ts";
import { documentation } from "./documentation.ts";
import { modules } from "./modules.ts";
import { performance } from "./performance.ts";
import { restrictedImports, restrictedProperties } from "./restrictions.ts";
import { tanstackQuery } from "./tanstackQuery.ts";

// Rules that need type information are not enabled. The compiler inside the linter cannot run the content
// mapper that turns each OpenAPI document into types, so in a WebApp every API type would be unknown to them.

const everyRuleOf = (prefix: string, plugin: ESLintPlugin) =>
  Object.fromEntries(Object.keys(plugin.rules ?? {}).map((name) => [`${prefix}/${name}`, "error" as const]));

const tests = ["**/*.test.ts", "**/*.test.tsx", "**/tests/**/*.ts", "**/tests/**/*.tsx"];

export const lintConfig: RslintConfig = [
  globalIgnores(["**/e2e/**", "**/dist/**", "**/*.generated.*", "**/translations/locale/**"]),

  {
    plugins: ["@typescript-eslint", "react", "react-hooks", "import", "promise", "unicorn", "jsx-a11y"],
    rules: {
      ...baselineRules,

      "@typescript-eslint/no-unused-vars": ["error", { argsIgnorePattern: "^_", varsIgnorePattern: "^_" }],
      "@typescript-eslint/no-unused-expressions": "error",
      "@typescript-eslint/consistent-type-imports": "error",
      "@typescript-eslint/no-explicit-any": "error",

      // 200 lines per file and 150 lines per function, not counting blank lines and comments.
      "max-lines": ["error", { max: 200, skipBlankLines: true, skipComments: true }],
      "max-lines-per-function": ["error", { max: 150, skipBlankLines: true, skipComments: true }],

      "no-await-in-loop": "error",
      "no-restricted-imports": ["error", restrictedImports],
      "no-restricted-properties": ["error", ...restrictedProperties],

      "import/first": "error",
      // Packages first, then the system's own "@/" modules, then neighbouring files.
      "import/order": [
        "error",
        {
          groups: [["builtin", "external"], "internal", ["parent", "sibling", "index"]],
          pathGroups: [{ pattern: "@/**", group: "internal" }]
        }
      ],
      "import/no-anonymous-default-export": "error",
      "import/no-cycle": "error",
      "import/no-duplicates": "error",
      "import/no-self-import": "error",

      "promise/no-callback-in-promise": "error",
      "promise/no-multiple-resolved": "error",

      "react-hooks/exhaustive-deps": "error",
      "react-hooks/rules-of-hooks": "error",
      "react/jsx-curly-brace-presence": "error",
      "react/jsx-key": "error",
      "react/no-children-prop": "error",
      "react/self-closing-comp": "error",

      // A hidden file input is opened by a labelled button, and the other elements label themselves.
      "jsx-a11y/control-has-associated-label": [
        "error",
        { ignoreElements: ["audio", "canvas", "embed", "input", "textarea", "tr", "video"] }
      ],

      "unicorn/no-useless-spread": "error",
      "unicorn/prefer-array-flat-map": "error",
      "unicorn/prefer-string-slice": "error"
    }
  },

  {
    plugins: {
      correctness,
      "date-formatting": dateFormatting,
      documentation,
      modules,
      performance,
      "tanstack-query": tanstackQuery
    },
    rules: {
      ...everyRuleOf("correctness", correctness),
      ...everyRuleOf("documentation", documentation),
      "date-formatting/no-ambiguous-date-formatting": "error",
      "modules/no-barrel-file": "error",
      "performance/no-accumulating-spread": "error",
      "tanstack-query/no-misplaced-options": "error"
    }
  },

  {
    files: [...tests, "**/shared-webapp/ui/**"],
    rules: { "max-lines": "off", "max-lines-per-function": "off" }
  },
  {
    // The two places that format dates for everyone else.
    files: ["**/shared-webapp/ui/components/Calendar.tsx", "**/shared-webapp/ui/hooks/useSmartDate.ts"],
    rules: { "date-formatting/no-ambiguous-date-formatting": "off" }
  },
  {
    // The wrappers and the routers that the import restrictions point everyone else to.
    files: [
      "**/shared-webapp/ui/utils.ts",
      "**/shared-webapp/ui/components/Chart.tsx",
      "**/main/WebApp/shared/lib/router/router.tsx",
      "**/back-office/WebApp/shared/lib/router/router.tsx"
    ],
    rules: { "no-restricted-imports": "off" }
  },
  {
    // Each API client passes on the types and enums of its OpenAPI document.
    files: ["**/shared/lib/api/client.ts"],
    rules: { "modules/no-barrel-file": "off" }
  }
];
