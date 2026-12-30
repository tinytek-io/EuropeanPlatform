import type { ESLintPlugin } from "rstack/lint";

import { type CallExpression, isIdentifier, isMemberExpression, type RuleContext } from "./syntaxTree.ts";

// Bans Date methods that produce ambiguous locale-dependent formats (d/m/y vs m/d/y).
// Use useFormatDate() from @repo/ui/hooks/useSmartDate instead, which formats dates
// consistently according to the app's selected language.

const bannedMethods = ["toLocaleDateString", "toLocaleString", "toLocaleTimeString"];

const noAmbiguousDateFormatting = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow ambiguous date formatting methods. Use useFormatDate() from @repo/ui/hooks/useSmartDate instead."
    }
  },
  create(context: RuleContext) {
    return {
      CallExpression(node: CallExpression) {
        const callee = node.callee;
        if (!isMemberExpression(callee) || !isIdentifier(callee.property)) return;

        const method = callee.property.name;
        if (!bannedMethods.includes(method)) return;

        context.report({
          node,
          message: `\`${method}()\` produces ambiguous date formats. Use useFormatDate() from @repo/ui/hooks/useSmartDate instead.`
        });
      }
    };
  }
};

export const dateFormatting: ESLintPlugin = {
  meta: { name: "date-formatting" },
  rules: { "no-ambiguous-date-formatting": noAmbiguousDateFormatting }
};
