import type { ESLintPlugin } from "rstack/lint";

import {
  badArrayMethodOnArguments,
  badMinMaxFunc,
  badReplaceAllArg,
  numberArgOutOfRange,
  uninvokedArrayCallback
} from "./correctnessCalls.ts";
import {
  badCharAtComparison,
  badComparisonSequence,
  badObjectLiteralComparison,
  constComparisons,
  doubleComparisons
} from "./correctnessComparisons.ts";
import { erasingOp, missingThrow, onlyUsedInRecursion } from "./correctnessStatements.ts";

// Rules for code that is almost always a mistake and that the linter has no built-in rule for.
export const correctness: ESLintPlugin = {
  meta: { name: "correctness" },
  rules: {
    "bad-array-method-on-arguments": badArrayMethodOnArguments,
    "bad-char-at-comparison": badCharAtComparison,
    "bad-comparison-sequence": badComparisonSequence,
    "bad-min-max-func": badMinMaxFunc,
    "bad-object-literal-comparison": badObjectLiteralComparison,
    "bad-replace-all-arg": badReplaceAllArg,
    "const-comparisons": constComparisons,
    "double-comparisons": doubleComparisons,
    "erasing-op": erasingOp,
    "missing-throw": missingThrow,
    "number-arg-out-of-range": numberArgOutOfRange,
    "only-used-in-recursion": onlyUsedInRecursion,
    "uninvoked-array-callback": uninvokedArrayCallback
  }
};
