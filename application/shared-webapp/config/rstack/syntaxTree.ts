// The few parts of the ESLint syntax tree and rule context that the repository's own lint rules read.

export type Node = { type: string };
export type Identifier = Node & { type: "Identifier"; name: string };
export type Literal = Node & { type: "Literal"; value: unknown };
export type MemberExpression = Node & { type: "MemberExpression"; object: Node; property: Node };
export type CallExpression = Node & { type: "CallExpression"; callee: Node; arguments: Node[] };
export type Property = Node & { type: "Property"; key: Node };
export type ObjectExpression = Node & { type: "ObjectExpression"; properties: Node[] };

// A node of any kind, for rules that look at many kinds: every part is optional and is checked before use.
export type Tree = Node & {
  parent?: Tree;
  name?: string;
  value?: unknown;
  operator?: string;
  left?: Tree;
  right?: Tree;
  object?: Tree;
  property?: Tree;
  callee?: Tree;
  arguments?: Tree[];
  argument?: Tree | null;
  params?: Tree[];
  id?: Tree | null;
  computed?: boolean;
  generator?: boolean;
  regex?: { pattern: string; flags: string };
};

export type Location = { start: { line: number; column: number }; end: { line: number; column: number } };
export type Comment = { type: "Block" | "Line"; value: string; loc: Location };
export type Variable = { name: string; references: { identifier: Tree }[] };

export type SourceCode = {
  getText(node: Node): string;
  getAllComments(): Comment[];
  getCommentsBefore(node: Node): Comment[];
  getDeclaredVariables(node: Node): Variable[];
};

export type Finding = { message: string } & ({ node: Node } | { loc: Location });
export type RuleContext = { sourceCode: SourceCode; report(finding: Finding): void };
export type Visitor = Record<string, (node: Tree) => void>;

export function rule(description: string, create: (context: RuleContext) => Visitor) {
  return { meta: { type: "problem", docs: { description } }, create };
}

export function isIdentifier(node: Node): node is Identifier {
  return node.type === "Identifier";
}

export function isMemberExpression(node: Node): node is MemberExpression {
  return node.type === "MemberExpression";
}

/** The name of the method when the node is a call such as `value.method(...)`. */
export function calledMethod(node: Tree): string | undefined {
  const callee = node.type === "CallExpression" ? node.callee : undefined;
  if (callee?.type !== "MemberExpression" || callee.computed) return undefined;
  return callee.property?.name;
}

export function numberOf(node: Tree | null | undefined): number | undefined {
  if (node?.type === "Literal" && typeof node.value === "number") return node.value;
  if (node?.type === "UnaryExpression" && node.operator === "-") {
    const value = numberOf(node.argument);
    return value === undefined ? undefined : -value;
  }
  return undefined;
}
