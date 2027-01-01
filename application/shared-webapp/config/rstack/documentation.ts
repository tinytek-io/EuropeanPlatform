import type { ESLintPlugin } from "rstack/lint";

import { documentationOf, readAll, type Tag } from "./documentationComments.ts";
import { knownTags } from "./documentationTags.ts";
import { rule, type RuleContext, type Tree } from "./syntaxTree.ts";

// Rules for documentation comments. TypeScript declares the types, so these keep the comments from saying
// something the code does not.

const isProperty = (tag: Tag) => tag.tag === "property" || tag.tag === "prop";

/** A rule that looks at every tag of every documentation comment in the file. */
function tagRule(description: string, check: (tag: Tag, all: Tag[]) => string | undefined) {
  return rule(description, (context: RuleContext) => ({
    Program() {
      for (const { tags } of readAll(context.sourceCode)) {
        for (const tag of tags) {
          const message = check(tag, tags);
          if (message) context.report({ loc: tag.loc, message });
        }
      }
    }
  }));
}

const checkTagNames = tagRule("Disallow unknown documentation tags.", (tag) =>
  knownTags.includes(tag.tag) ? undefined : `@${tag.tag} is not a documentation tag.`
);

const checkPropertyNames = tagRule("Disallow duplicate and unrooted @property names.", (tag, all) => {
  if (!isProperty(tag) || !tag.name) return undefined;
  const properties = all.filter(isProperty);
  if (properties.find((other) => other.name === tag.name) !== tag) return `@property ${tag.name} is declared twice.`;
  const parent = tag.name.split(".").slice(0, -1).join(".");
  const hasParent = !parent || properties.some((other) => other.name === parent);
  return hasParent ? undefined : `@property ${tag.name} has no @property ${parent} above it.`;
});

const noDefaults = tagRule("Disallow default values in documentation tags.", (tag) => {
  if (["param", "arg", "argument"].includes(tag.tag) && tag.name?.includes("=")) {
    return "State the default value in the code, not in the comment.";
  }
  const hasValue = Boolean(tag.name || tag.description);
  return ["default", "defaultValue", "defaultvalue"].includes(tag.tag) && hasValue
    ? "State the default value in the code, not in the comment."
    : undefined;
});

const requirePropertyName = tagRule("Require a name on every @property.", (tag) =>
  isProperty(tag) && !tag.name ? "@property needs a name." : undefined
);

const requirePropertyType = tagRule("Require a type on every @property.", (tag) =>
  isProperty(tag) && !tag.type ? "@property needs a type in braces." : undefined
);

const requirePropertyDescription = tagRule("Require a description on every @property.", (tag) =>
  isProperty(tag) && !tag.description ? "@property needs a description." : undefined
);

const objectTypes = ["object", "Object", "PlainObject"];

const requireProperty = tagRule("Require @property on an object @typedef or @namespace.", (tag, all) => {
  if ((tag.tag !== "typedef" && tag.tag !== "namespace") || !objectTypes.includes(tag.type ?? "")) return undefined;
  return all.some(isProperty) ? undefined : `An object @${tag.tag} needs a @property for each of its properties.`;
});

const classTags = ["class", "constructor"];

const implementsOnClasses = rule("Disallow @implements on anything but a class.", (context) => {
  function check(node: Tree) {
    const tags = documentationOf(context.sourceCode, node)?.tags ?? [];
    const implemented = tags.find((tag) => tag.tag === "implements");
    if (!implemented || tags.some((tag) => classTags.includes(tag.tag))) return;
    context.report({ loc: implemented.loc, message: "@implements belongs on a class, not on a function." });
  }
  return { FunctionDeclaration: check, FunctionExpression: check, ArrowFunctionExpression: check };
});

const yieldTags = ["yields", "yield", "inheritdoc", "inheritDoc", "override", "abstract", "virtual"];
const functions = ["FunctionDeclaration", "FunctionExpression", "ArrowFunctionExpression"];

const requireYields = rule("Require @yields on a documented generator that yields a value.", (context) => {
  const reported = new Set<Tree>();
  return {
    YieldExpression(node) {
      let generator = node.parent;
      while (generator && !functions.includes(generator.type)) generator = generator.parent;
      if (!node.argument || !generator || reported.has(generator)) return;

      const documentation = documentationOf(context.sourceCode, generator);
      if (!documentation || documentation.tags.some((tag) => yieldTags.includes(tag.tag))) return;
      reported.add(generator);
      context.report({ loc: documentation.loc, message: "Describe what the generator yields with @yields." });
    }
  };
});

export const documentation: ESLintPlugin = {
  meta: { name: "documentation" },
  rules: {
    "check-property-names": checkPropertyNames,
    "check-tag-names": checkTagNames,
    "implements-on-classes": implementsOnClasses,
    "no-defaults": noDefaults,
    "require-property": requireProperty,
    "require-property-description": requirePropertyDescription,
    "require-property-name": requirePropertyName,
    "require-property-type": requirePropertyType,
    "require-yields": requireYields
  }
};
