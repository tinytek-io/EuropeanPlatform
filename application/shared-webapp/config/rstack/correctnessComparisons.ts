import { calledMethod, numberOf, rule, type RuleContext, type Tree } from "./syntaxTree.ts";

// Comparisons that cannot mean what was written.

const equality = ["==", "===", "!=", "!=="];
const ordering = ["<", "<=", ">", ">="];
const flipped: Record<string, string> = { "<": ">", "<=": ">=", ">": "<", ">=": "<=" };

function isComparison(node: Tree | undefined): node is Tree & { left: Tree; right: Tree; operator: string } {
  return node?.type === "BinaryExpression" && [...equality, ...ordering].includes(node.operator ?? "");
}

// Incorrect: text.charAt(0) === "ab"
export const badCharAtComparison = rule(
  "Disallow comparing charAt() with a string longer than one character.",
  (context) => ({
    BinaryExpression(node) {
      if (!equality.includes(node.operator ?? "") || !node.left || !node.right) return;
      for (const [call, text] of [
        [node.left, node.right],
        [node.right, node.left]
      ]) {
        if (calledMethod(call) === "charAt" && typeof text.value === "string" && text.value.length > 1) {
          context.report({ node, message: "charAt() returns one character, so this comparison is never true." });
        }
      }
    }
  })
);

// Incorrect: low < value < high
export const badComparisonSequence = rule("Disallow chained comparisons.", (context) => ({
  BinaryExpression(node) {
    if (!isComparison(node) || !isComparison(node.left)) return;
    context.report({
      node,
      message: "A chained comparison compares a boolean with a value. Compare each pair with &&."
    });
  }
}));

// Incorrect: value === {} or value !== []
export const badObjectLiteralComparison = rule(
  "Disallow comparing with an empty object or array literal.",
  (context) => ({
    BinaryExpression(node) {
      if (!equality.includes(node.operator ?? "")) return;
      const isEmptyLiteral = (side: Tree | undefined) =>
        (side?.type === "ObjectExpression" && (side as Tree & { properties: Tree[] }).properties.length === 0) ||
        (side?.type === "ArrayExpression" && (side as Tree & { elements: Tree[] }).elements.length === 0);
      if (!isEmptyLiteral(node.left) && !isEmptyLiteral(node.right)) return;
      context.report({
        node,
        message: "A new object or array is never equal to another value. Check its length or keys."
      });
    }
  })
);

type Bound = { subject: string; operator: string; limit: number };

function boundOf(context: RuleContext, node: Tree | undefined): Bound | undefined {
  if (!isComparison(node) || !ordering.includes(node.operator)) return undefined;
  const right = numberOf(node.right);
  if (right !== undefined)
    return { subject: context.sourceCode.getText(node.left), operator: node.operator, limit: right };
  const left = numberOf(node.left);
  if (left === undefined) return undefined;
  return { subject: context.sourceCode.getText(node.right), operator: flipped[node.operator], limit: left };
}

function isImpossible(lower: Bound, upper: Bound): boolean {
  const bothInclusive = lower.operator === ">=" && upper.operator === "<=";
  return bothInclusive ? lower.limit > upper.limit : lower.limit >= upper.limit;
}

// Incorrect: status < 400 && status > 500 (never true), value > 5 && value > 3 (one part is redundant), a < a
export const constComparisons = rule("Disallow comparisons that are always true or always false.", (context) => ({
  BinaryExpression(node) {
    if (!ordering.includes(node.operator ?? "") || !node.left || !node.right) return;
    if (context.sourceCode.getText(node.left) !== context.sourceCode.getText(node.right)) return;
    context.report({ node, message: "Both sides are the same, so the result never changes." });
  },
  LogicalExpression(node) {
    if (node.operator !== "&&") return;
    const first = boundOf(context, node.left);
    const second = boundOf(context, node.right);
    if (!first || !second || first.subject !== second.subject) return;

    const firstIsLower = first.operator.startsWith(">");
    if (firstIsLower === second.operator.startsWith(">")) {
      context.report({ node, message: "One of these comparisons already implies the other." });
    } else if (firstIsLower ? isImpossible(first, second) : isImpossible(second, first)) {
      context.report({ node, message: "No value satisfies both comparisons, so this is always false." });
    }
  }
}));

const combined: Record<string, string> = {
  "|| < ==": "<=",
  "|| == >": ">=",
  "|| < >": "!=",
  "&& <= >=": "=="
};

// Incorrect: a === b || a < b. Correct: a <= b
export const doubleComparisons = rule("Disallow two comparisons that one operator expresses.", (context) => ({
  LogicalExpression(node) {
    const { left, right } = node;
    if (!isComparison(left) || !isComparison(right)) return;
    const text = (side: Tree) => context.sourceCode.getText(side);
    if (text(left.left) !== text(right.left) || text(left.right) !== text(right.right)) return;

    const operators = [left.operator, right.operator].map((operator) => operator.replace("===", "==")).sort();
    const single = combined[`${node.operator} ${operators.join(" ")}`];
    if (single)
      context.report({ node, message: `These two comparisons are the same as one \`${single}\` comparison.` });
  }
}));
