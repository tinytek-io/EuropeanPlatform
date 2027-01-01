import { numberOf, rule, type Tree } from "./syntaxTree.ts";

// Operations, statements and parameters that have no effect.

// Incorrect: value * 0, value & 0, 0 / value
export const erasingOp = rule("Disallow operations that always give zero.", (context) => ({
  BinaryExpression(node) {
    const left = numberOf(node.left);
    const right = numberOf(node.right);
    const isErased =
      ((node.operator === "*" || node.operator === "&") && (left === 0 || right === 0)) ||
      (node.operator === "/" && left === 0);
    if (isErased) context.report({ node, message: "This operation is always zero." });
  }
}));

// Incorrect: new Error("Failed"); Correct: throw new Error("Failed");
export const missingThrow = rule("Disallow creating an error without throwing it.", (context) => ({
  NewExpression(node) {
    if (node.parent?.type !== "ExpressionStatement" || !node.callee?.name?.endsWith("Error")) return;
    context.report({ node, message: "The error is created but never thrown. Add `throw`." });
  }
}));

const functions = ["FunctionDeclaration", "FunctionExpression", "ArrowFunctionExpression"];

function nameOf(node: Tree): string | undefined {
  if (node.id?.name) return node.id.name;
  return node.parent?.type === "VariableDeclarator" ? node.parent.id?.name : undefined;
}

// Incorrect: function count(items, depth) { return items.length ? count(items.slice(1), depth) : 0; }
export const onlyUsedInRecursion = rule(
  "Disallow parameters that are only passed on to the function itself.",
  (context) => {
    function check(node: Tree) {
      const name = nameOf(node);
      if (!name || !functions.includes(node.type)) return;
      const parameters = node.params ?? [];

      for (const variable of context.sourceCode.getDeclaredVariables(node)) {
        const references = variable.references.map((reference) => reference.identifier);
        const index = parameters.findIndex(
          (parameter) => parameter.type === "Identifier" && parameter.name === variable.name
        );
        if (index === -1 || references.length === 0) continue;

        const isOnlyPassedOn = references.every((reference) => {
          const call = reference.parent;
          return call?.type === "CallExpression" && call.callee?.name === name && call.arguments?.[index] === reference;
        });
        if (isOnlyPassedOn) {
          context.report({
            node: parameters[index],
            message: `\`${parameters[index].name}\` is only passed on to ${name}() itself, so it does nothing. Remove it.`
          });
        }
      }
    }
    return { FunctionDeclaration: check, FunctionExpression: check, ArrowFunctionExpression: check };
  }
);
