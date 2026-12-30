import type { ESLintPlugin } from "rstack/lint";

import { isIdentifier, isMemberExpression, type Node, type RuleContext } from "./syntaxTree.ts";

// Bans spreading an accumulator into a new array or object on every step, which copies everything collected so
// far each time and turns a linear pass into a quadratic one.
//
// Incorrect: items.reduce((all, item) => ({ ...all, [item.id]: item }), {})
// Incorrect: for (const item of items) all = [...all, item];
// Correct:   push to the array or assign the key, or use Object.fromEntries / map.

type Parented = Node & { parent?: Parented };
type FunctionNode = Parented & { params: Node[] };
type CallNode = Parented & { callee: Node; arguments: Node[] };
type Assignment = Parented & { left: Node; right: Node };
type Spread = Parented & { argument: Node };

const functions = ["ArrowFunctionExpression", "FunctionExpression", "FunctionDeclaration"];
const loops = ["ForStatement", "ForInStatement", "ForOfStatement", "WhileStatement", "DoWhileStatement"];
const reducers = ["reduce", "reduceRight"];

function isReduceCallback(node: Parented, accumulator: string): boolean {
  if (!functions.includes(node.type)) return false;
  const first = (node as FunctionNode).params[0];
  if (!first || !isIdentifier(first) || first.name !== accumulator) return false;

  const call = node.parent as CallNode | undefined;
  if (call?.type !== "CallExpression" || call.arguments[0] !== node || !isMemberExpression(call.callee)) return false;
  const method = call.callee.property;
  return isIdentifier(method) && reducers.includes(method.name);
}

function isReassignedInLoop(literal: Parented, accumulator: string): boolean {
  const assignment = literal.parent as Assignment | undefined;
  if (assignment?.type !== "AssignmentExpression" || assignment.right !== literal) return false;
  if (!isIdentifier(assignment.left) || assignment.left.name !== accumulator) return false;

  for (let node = assignment.parent; node; node = node.parent) {
    if (loops.includes(node.type)) return true;
    if (functions.includes(node.type)) return false;
  }
  return false;
}

function isInReduceCallback(spread: Parented, accumulator: string): boolean {
  for (let node = spread.parent; node; node = node.parent) {
    if (isReduceCallback(node, accumulator)) return true;
  }
  return false;
}

const noAccumulatingSpread = {
  meta: {
    type: "problem",
    docs: { description: "Disallow spreading an accumulator on every step of a reduce or a loop." }
  },
  create(context: RuleContext) {
    return {
      SpreadElement(node: Spread) {
        if (!isIdentifier(node.argument) || !node.parent) return;
        const accumulator = node.argument.name;
        if (!isInReduceCallback(node, accumulator) && !isReassignedInLoop(node.parent, accumulator)) return;

        context.report({
          node,
          message: `Spreading \`${accumulator}\` on every step copies everything collected so far. Add to it in place instead.`
        });
      }
    };
  }
};

export const performance: ESLintPlugin = {
  meta: { name: "performance" },
  rules: { "no-accumulating-spread": noAccumulatingSpread }
};
