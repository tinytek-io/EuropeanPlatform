import type { ESLintPlugin } from "rstack/lint";

import type { Node, RuleContext } from "./syntaxTree.ts";

// Bans barrel files: a file that passes on everything another module exports. A barrel pulls every module behind
// it into each file that imports one name from it, which slows the build and hides where a name comes from.
// Import each name from the file that declares it.

const noBarrelFile = {
  meta: {
    type: "problem",
    docs: { description: "Disallow re-exporting everything from another module." }
  },
  create(context: RuleContext) {
    return {
      ExportAllDeclaration(node: Node) {
        context.report({
          node,
          message: "Do not re-export everything from another module. Import each name from the file that declares it."
        });
      }
    };
  }
};

export const modules: ESLintPlugin = {
  meta: { name: "modules" },
  rules: { "no-barrel-file": noBarrelFile }
};
