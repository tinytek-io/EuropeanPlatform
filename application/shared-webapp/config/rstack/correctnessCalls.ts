import { calledMethod, numberOf, rule, type Tree } from "./syntaxTree.ts";

// Calls that cannot do what was written.

const arrayMethods = [
  "at",
  "concat",
  "copyWithin",
  "entries",
  "every",
  "fill",
  "filter",
  "find",
  "findIndex",
  "findLast",
  "findLastIndex",
  "flat",
  "flatMap",
  "forEach",
  "includes",
  "indexOf",
  "join",
  "keys",
  "lastIndexOf",
  "map",
  "pop",
  "push",
  "reduce",
  "reduceRight",
  "reverse",
  "shift",
  "slice",
  "some",
  "sort",
  "splice",
  "toReversed",
  "toSorted",
  "toSpliced",
  "unshift",
  "values",
  "with"
];

// Incorrect: arguments.map(...)
export const badArrayMethodOnArguments = rule("Disallow array methods on the arguments object.", (context) => ({
  CallExpression(node) {
    const method = calledMethod(node);
    if (!method || !arrayMethods.includes(method) || node.callee?.object?.name !== "arguments") return;
    context.report({ node, message: `\`arguments\` is not an array and has no ${method}(). Use a rest parameter.` });
  }
}));

function mathCall(node: Tree | undefined): "min" | "max" | undefined {
  const method = node ? calledMethod(node) : undefined;
  if (node?.callee?.object?.name !== "Math") return undefined;
  return method === "min" || method === "max" ? method : undefined;
}

function limitOf(node: Tree): number | undefined {
  return (node.arguments ?? []).map((argument) => numberOf(argument)).find((value) => value !== undefined);
}

// Incorrect: Math.min(Math.max(value, 100), 0), which is always 0
export const badMinMaxFunc = rule("Disallow Math.min and Math.max combined so the result is constant.", (context) => ({
  CallExpression(node) {
    const outer = mathCall(node);
    const outerLimit = limitOf(node);
    if (!outer || outerLimit === undefined) return;

    for (const inner of node.arguments ?? []) {
      const innerLimit = limitOf(inner);
      if (!mathCall(inner) || mathCall(inner) === outer || innerLimit === undefined) continue;
      const isConstant = outer === "min" ? innerLimit > outerLimit : innerLimit < outerLimit;
      if (isConstant)
        context.report({ node, message: `The limits are the wrong way round, so this is always ${outerLimit}.` });
    }
  }
}));

// Incorrect: text.replaceAll(/a/, "b"), which throws
export const badReplaceAllArg = rule(
  "Disallow replaceAll() with a regular expression that lacks the g flag.",
  (context) => ({
    CallExpression(node) {
      const pattern = node.arguments?.[0];
      if (calledMethod(node) !== "replaceAll" || !pattern?.regex || pattern.regex.flags.includes("g")) return;
      context.report({ node: pattern, message: "replaceAll() throws when its regular expression has no g flag." });
    }
  })
);

const ranges: Record<string, [number, number]> = {
  toString: [2, 36],
  toFixed: [0, 20],
  toExponential: [0, 20],
  toPrecision: [1, 21]
};

// Incorrect: value.toString(1), value.toFixed(40)
export const numberArgOutOfRange = rule(
  "Disallow number formatting arguments outside the allowed range.",
  (context) => ({
    CallExpression(node) {
      const method = calledMethod(node);
      const range = method ? ranges[method] : undefined;
      const value = numberOf(node.arguments?.[0]);
      if (!range || value === undefined || (value >= range[0] && value <= range[1])) return;
      context.report({ node, message: `${method}() accepts ${range[0]} to ${range[1]}, not ${value}.` });
    }
  })
);

const callbackMethods = [
  "every",
  "filter",
  "find",
  "findIndex",
  "findLast",
  "findLastIndex",
  "flatMap",
  "forEach",
  "map",
  "reduce",
  "reduceRight",
  "some"
];

// Incorrect: new Array(5).map(() => 0), which stays empty. Correct: Array.from({ length: 5 }, () => 0)
export const uninvokedArrayCallback = rule("Disallow callbacks on an array that has only empty slots.", (context) => ({
  CallExpression(node) {
    const method = calledMethod(node);
    const array = node.callee?.object;
    if (!method || !callbackMethods.includes(method)) return;
    if (array?.type !== "NewExpression" || array.callee?.name !== "Array" || array.arguments?.length !== 1) return;
    if (array.arguments[0].type === "SpreadElement") return;
    context.report({ node, message: `${method}() skips empty slots, so the callback never runs. Use Array.from().` });
  }
}));
