import type { ESLintPlugin } from "rstack/lint";

import {
  type CallExpression,
  isIdentifier,
  isMemberExpression,
  type Literal,
  type Node,
  type ObjectExpression,
  type Property,
  type RuleContext
} from "./syntaxTree.ts";

// Catches TanStack Query options accidentally placed in the init argument (3rd arg) of api.useQuery()
// instead of the options argument (4th arg), and reports the mistake by name whatever the init type accepts.
//
// Correct:   api.useQuery("get", "/api/path", { params: {...} }, { enabled: true })
// Incorrect: api.useQuery("get", "/api/path", { params: {...}, enabled: true })

const tanstackQueryOptions = [
  "enabled",
  "staleTime",
  "gcTime",
  "retry",
  "select",
  "placeholderData",
  "throwOnError",
  "refetchInterval"
];

function isApiUseQuery(callee: Node): boolean {
  if (!isMemberExpression(callee)) return false;
  const { object, property } = callee;
  return isIdentifier(object) && object.name === "api" && isIdentifier(property) && property.name === "useQuery";
}

function keyNameOf(property: Node): unknown {
  if (property.type !== "Property") return undefined;
  const key = (property as Property).key;
  if (isIdentifier(key)) return key.name;
  return key.type === "Literal" ? (key as Literal).value : undefined;
}

const noMisplacedOptions = {
  meta: {
    type: "problem",
    docs: { description: "Disallow TanStack Query options in the init argument (3rd arg) of api.useQuery()" }
  },
  create(context: RuleContext) {
    return {
      CallExpression(node: CallExpression) {
        if (!isApiUseQuery(node.callee)) return;

        const init = node.arguments[2];
        if (init?.type !== "ObjectExpression") return;

        for (const property of (init as ObjectExpression).properties) {
          const keyName = keyNameOf(property);
          if (typeof keyName !== "string" || !tanstackQueryOptions.includes(keyName)) continue;

          context.report({
            node: property,
            message: `TanStack Query option \`${keyName}\` is in the init argument (3rd arg). Move it to the options argument (4th arg) of api.useQuery().`
          });
        }
      }
    };
  }
};

export const tanstackQuery: ESLintPlugin = {
  meta: { name: "tanstack-query" },
  rules: { "no-misplaced-options": noMisplacedOptions }
};
