import type { Comment, Location, SourceCode, Tree } from "./syntaxTree.ts";

// Reads the tags of documentation comments: block comments that start with two stars.

export type Tag = { tag: string; type?: string; name?: string; description: string; loc: Location };
export type Documentation = { tags: Tag[]; loc: Location };

const tagLine = /^@(\w+)(?:\s+\{([^}]*)\})?(?:\s+(\[[^\]]*\]|[^\s-]\S*))?(?:\s+-?\s*(.*))?$/;

export function read(comment: Comment): Documentation | undefined {
  if (comment.type !== "Block" || !comment.value.startsWith("*")) return undefined;

  const tags: Tag[] = [];
  comment.value.split("\n").forEach((raw, index) => {
    const match = tagLine.exec(raw.replace(/^\s*\*+\s?/, "").trim());
    if (!match) return;
    const line = comment.loc.start.line + index;
    const loc = { start: { line, column: 0 }, end: { line, column: raw.length } };
    tags.push({ tag: match[1], type: match[2], name: match[3], description: match[4] ?? "", loc });
  });
  return { tags, loc: comment.loc };
}

export function readAll(sourceCode: SourceCode): Documentation[] {
  return sourceCode.getAllComments().flatMap((comment) => read(comment) ?? []);
}

const wrappers = ["ExportNamedDeclaration", "ExportDefaultDeclaration", "VariableDeclaration", "VariableDeclarator"];

/** The documentation comment written above a function, also when the function is exported or assigned. */
export function documentationOf(sourceCode: SourceCode, node: Tree): Documentation | undefined {
  let documented = node;
  while (documented.parent && wrappers.includes(documented.parent.type)) documented = documented.parent;
  return sourceCode
    .getCommentsBefore(documented)
    .flatMap((comment) => read(comment) ?? [])
    .at(-1);
}
