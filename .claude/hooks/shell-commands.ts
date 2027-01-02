// The shell syntax the Bash hooks need: a command line split into its simple commands, and the executable of each.
// Nothing is evaluated. Run `node --test .claude/hooks/tests/shell-commands.test.ts` after changing this file.

// A simple command and the scope it runs in. A subshell and a command substitution have a scope of their own, so
// that a variable assigned there does not reach the commands outside it. The input is the text of the here-documents
// of its line, which is a script when the command is a shell. A command of a pipeline or in the background is
// isolated: it runs in a process of its own, so a variable assigned there does not last either. A conditional command
// follows && or ||, so it may not run at all.
type ShellCommand = { words: string[]; scope: number; input: string[]; isolated: boolean; conditional: boolean };
type HereDocument = { delimiter: string; expands: boolean; firstCommand: number };

// Splits a command line into simple commands and their arguments, the way the shell does: quotes group an argument,
// a redirection is not an argument, and a separator, a subshell, a command substitution or a here-document starts or
// ends a command. Nothing is evaluated; a command substitution becomes a command of its own and leaves a placeholder
// in the argument that held it. parents[scope] is the scope around a scope.
export function splitScopedCommands(text: string): { commands: ShellCommand[]; parents: number[] } {
  const commands: ShellCommand[] = [];
  const parents: number[] = [-1];
  // The here-documents that start on the current line; their bodies follow the next line end at any level
  let hereDocuments: HereDocument[] = [];
  let position = 0;

  const lineEndFrom = (start: number) => {
    const lineEnd = text.indexOf("\n", start);
    return lineEnd === -1 ? text.length : lineEnd;
  };

  // The terminator is the character that ends this level: ")" or "`" inside a nested level, "" at the top
  const parse = (terminator: string, scope: number) => {
    let words: string[] = [];
    let word = "";
    let hasWord = false;
    let isRedirectionTarget = false;
    let isInPipeline = false;
    let isConditional = false;
    // The groups and blocks that are open at this level, each with the command it starts at
    const openBlocks: { firstCommand: number; isolated: boolean }[] = [];

    const finishWord = () => {
      if (hasWord && !isRedirectionTarget) words.push(word);
      if (hasWord) isRedirectionTarget = false;
      word = "";
      hasWord = false;
    };
    const finishCommand = (endsIsolated = false) => {
      finishWord();
      isRedirectionTarget = false;
      if (words.length > 0) {
        let isolated = isInPipeline || endsIsolated;
        if (closers.has(words[0])) {
          // A group or a block of a pipeline or in the background runs in a process of its own, with all its commands
          const block = openBlocks.pop();
          isolated ||= block?.isolated ?? false;
          if (block !== undefined && isolated) for (const command of commands.slice(block.firstCommand)) command.isolated = true;
        }
        for (const leading of words) {
          if (openers.has(leading)) openBlocks.push({ firstCommand: commands.length, isolated: isInPipeline });
          if (namingOpeners.has(leading) || !(openers.has(leading) || blockKeywords.has(leading))) break;
        }
        commands.push({ words, scope, input: [], isolated, conditional: isConditional });
        isInPipeline = false;
        isConditional = false;
      }
      words = [];
    };
    const parseNested = (end: string) => {
      parents.push(scope);
      parse(end, parents.length - 1);
    };
    const substitute = (end: string) => {
      parseNested(end);
      word += "SUBSTITUTION";
      hasWord = true;
    };

    // The text between the braces of ${name:-text} is not an argument, but the shell still runs the substitutions in it
    const skipExpansionBody = () => {
      const endsLevel = () => terminator === "`" && text[position] === "`";
      while (position < text.length && text[position] !== "}" && !endsLevel()) {
        if (text[position] === "\\") {
          position += 2;
        } else if (text[position] === "'") {
          const end = text.indexOf("'", position + 1);
          position = end === -1 ? text.length : end + 1;
        } else if (text.startsWith("${", position)) {
          position += 2;
          skipExpansionBody();
        } else if (text.startsWith("$(", position)) {
          position += 2;
          parseNested(")");
        } else if (text[position] === "`") {
          position++;
          parseNested("`");
        } else {
          position++;
        }
      }
      if (text[position] === "}") position++;
    };

    // A parameter expansion such as $name or ${name} leaves a placeholder, since its value is not known here
    const readExpansion = (): boolean => {
      if (text.startsWith("${", position)) {
        position += 2;
        skipExpansionBody();
      } else {
        const match = /^\$([A-Za-z_][A-Za-z0-9_]*|[0-9@*#?!$-])/.exec(text.slice(position, position + 200));
        if (match === null) return false;
        position += match[0].length;
      }
      word += "EXPANSION";
      hasWord = true;
      return true;
    };

    // The character that an escape of an ANSI-C quoted string stands for; the position is after its backslash
    const readAnsiEscape = (): string => {
      const coded = /^(x[0-9A-Fa-f]{1,2}|u[0-9A-Fa-f]{1,4}|U[0-9A-Fa-f]{1,8}|[0-7]{1,3})/.exec(text.slice(position, position + 9));
      if (coded !== null) {
        position += coded[0].length;
        const isOctal = /^[0-7]/.test(coded[0]);
        return String.fromCodePoint(Math.min(Number.parseInt(isOctal ? coded[0] : coded[0].slice(1), isOctal ? 8 : 16), 0x10ffff));
      }
      const character = text[position] ?? "";
      position++;
      return ansiEscapes[character] ?? character;
    };

    const readHereDocumentDelimiter = (): HereDocument => {
      if (text[position] === "-") position++;
      while (text[position] === " " || text[position] === "\t") position++;
      let delimiter = "";
      let expands = true;
      while (position < text.length && !" \t\n;|&()<>".includes(text[position])) {
        const character = text[position];
        if (character === "'" || character === '"') {
          const end = text.indexOf(character, position + 1);
          const stop = end === -1 ? text.length : end;
          delimiter += text.slice(position + 1, stop);
          position = stop + 1;
          expands = false;
        } else if (character === "\\") {
          delimiter += text[position + 1] ?? "";
          position += 2;
          expands = false;
        } else {
          delimiter += character;
          position++;
        }
      }
      return { delimiter, expands, firstCommand: commands.length };
    };

    // The body of a here-document is text. Without a quoted delimiter the shell still runs the substitutions in it.
    const skipHereDocuments = () => {
      const pending = hereDocuments;
      hereDocuments = [];
      for (const { delimiter, expands, firstCommand } of pending) {
        const bodyStart = position;
        const lastCommand = commands.length;
        while (position < text.length) {
          const lineEnd = lineEndFrom(position);
          if (text.slice(position, lineEnd).replace(/^\t+/, "") === delimiter) {
            for (const command of commands.slice(firstCommand, lastCommand)) command.input.push(text.slice(bodyStart, position));
            position = Math.min(lineEnd + 1, text.length);
            break;
          }
          while (position < lineEnd) {
            if (expands && text[position] === "\\") {
              position += 2;
            } else if (expands && text.startsWith("$(", position)) {
              position += 2;
              parseNested(")");
            } else if (expands && text[position] === "`") {
              position++;
              parseNested("`");
            } else {
              position++;
            }
          }
          position = Math.max(position, Math.min(lineEnd + 1, text.length));
        }
      }
    };

    while (position < text.length) {
      const character = text[position];
      const next = text[position + 1];

      if (character === "'") {
        const end = text.indexOf("'", position + 1);
        const stop = end === -1 ? text.length : end;
        word += text.slice(position + 1, stop);
        hasWord = true;
        position = stop + 1;
      } else if (character === "$" && next === "'") {
        // An ANSI-C quoted string, in which a backslash starts an escape such as \n or \'
        hasWord = true;
        position += 2;
        while (position < text.length && text[position] !== "'") {
          if (text[position] === "\\") {
            position++;
            word += readAnsiEscape();
          } else {
            word += text[position];
            position++;
          }
        }
        position++;
      } else if (character === '"') {
        hasWord = true;
        position++;
        while (position < text.length && text[position] !== '"') {
          if (text[position] === "\\") {
            word += text[position + 1] ?? "";
            position += 2;
          } else if (text.startsWith("$(", position)) {
            position += 2;
            substitute(")");
          } else if (text[position] === "`") {
            position++;
            substitute("`");
          } else if (!readExpansion()) {
            word += text[position];
            position++;
          }
        }
        position++;
      } else if (character === "\\") {
        if (next !== undefined && next !== "\n") {
          word += next;
          hasWord = true;
        }
        position += 2;
      } else if (text.startsWith("$((", position)) {
        // An arithmetic expansion is a number, but the shell still runs the substitutions in it
        position += 3;
        while (position < text.length && !text.startsWith("))", position)) {
          if (text.startsWith("$(", position) && !text.startsWith("$((", position)) {
            position += 2;
            parseNested(")");
          } else if (text[position] === "`") {
            position++;
            parseNested("`");
          } else {
            position++;
          }
        }
        position += 2;
        word += "ARITHMETIC";
        hasWord = true;
      } else if ((character === "$" || character === "<" || character === ">") && next === "(") {
        position += 2;
        substitute(")");
      } else if (character === "`") {
        position++;
        if (terminator === "`") {
          finishCommand();
          return;
        }
        substitute("`");
      } else if (character === ")") {
        finishCommand();
        position++;
        if (terminator === ")") return;
      } else if (character === "(") {
        finishCommand();
        position++;
        parseNested(")");
      } else if (character === "|" && next !== "|") {
        finishCommand(true);
        isInPipeline = true;
        position += next === "&" ? 2 : 1;
      } else if (character === "&" && next !== "&" && next !== ">") {
        finishCommand(true);
        position++;
      } else if (character === ";" || character === "|" || (character === "&" && next === "&")) {
        finishCommand();
        isConditional = character !== ";";
        position += character === ";" ? 1 : 2;
      } else if (character === "\n") {
        finishCommand();
        position++;
        skipHereDocuments();
      } else if (character === " " || character === "\t") {
        finishWord();
        position++;
      } else if (character === "#" && !hasWord) {
        position = lineEndFrom(position);
      } else if (character === "<" && next === "<" && text[position + 2] !== "<") {
        finishWord();
        position += 2;
        hereDocuments.push(readHereDocumentDelimiter());
      } else if (character === "<" || character === ">" || character === "&") {
        // A redirection: an optional file descriptor before the operator, and the word after it as its target
        if (/^\d+$/.test(word)) {
          word = "";
          hasWord = false;
        }
        finishWord();
        while (position < text.length && "<>&|".includes(text[position])) position++;
        isRedirectionTarget = true;
      } else if (!readExpansion()) {
        word += character;
        hasWord = true;
        position++;
      }
    }
    finishCommand();
  };

  parse("", 0);
  return { commands, parents };
}

const ansiEscapes: Record<string, string> = { a: "\x07", b: "\b", e: "\x1b", E: "\x1b", f: "\f", n: "\n", r: "\r", t: "\t", v: "\v" };

export function splitCommands(text: string): string[][] {
  return splitScopedCommands(text).commands.map((command) => command.words);
}

const isAssignment = (word: string) => /^[A-Za-z_][A-Za-z0-9_]*=/.test(word);

// Words that run the command after them, or that only introduce it, with their options that take a value
const wrappers = new Map<string, string[]>([
  ["env", ["-u", "--unset", "-C", "--chdir"]],
  ["xargs", ["-I", "-n", "--max-args", "-P", "--max-procs", "-L", "--max-lines", "-s", "--max-chars", "-d", "--delimiter", "-E", "-a", "--arg-file"]],
  ["sudo", ["-u", "--user", "-g", "--group", "-h", "--host", "-p", "--prompt", "-C", "-D", "--chdir", "-r", "-t", "-U"]],
  ["timeout", ["-s", "--signal", "-k", "--kill-after"]],
  ["nice", ["-n", "--adjustment"]],
  ["time", ["-o", "--output", "-f", "--format"]],
  ["exec", ["-a"]],
  ...["command", "nohup", "builtin", "noglob", "nocorrect", "then", "do", "else", "elif", "if", "while", "until", "!", "{"].map((name): [string, string[]] => [name, []])
]);
export const exportingCommands = new Set(["export", "declare", "typeset", "readonly"]);
export const shells = new Set(["bash", "sh", "zsh"]);
export const blockOpeners = new Set(["if", "while", "until", "for", "select", "case"]);
export const blockClosers = new Set(["fi", "done", "esac"]);
// A word that opens a group or a block, the openers that a name follows instead of a command, the words that close
// one, and the words of a block that a command follows
const openers = new Set([...blockOpeners, "{"]);
const namingOpeners = new Set(["for", "select", "case"]);
const closers = new Set([...blockClosers, "}"]);
const blockKeywords = new Set(["then", "do", "else", "elif", "!", "time"]);
export const baseName = (path: string) => path.slice(path.lastIndexOf("/") + 1);

// The executable of a simple command, the assignments in front of it and its arguments. unsetsRepository tells that
// env runs the command without GH_REPO.
export function readInvocation(words: string[]): { assignments: string[]; executable: string; invocationArguments: string[]; unsetsRepository: boolean } {
  const assignments: string[] = [];
  let unsetsRepository = false;
  let index = 0;
  while (index < words.length) {
    if (isAssignment(words[index])) {
      assignments.push(words[index]);
      index++;
    } else if (wrappers.has(baseName(words[index]))) {
      const name = baseName(words[index]);
      // command -v and command -V look a name up instead of running it
      if (name === "command" && /^-[A-Za-z]*[vV]/.test(words[index + 1] ?? "")) break;
      const optionsWithValue = wrappers.get(name) ?? [];
      index++;
      while (index < words.length && words[index].startsWith("-")) {
        if (words[index] === "--") {
          index++;
          break;
        }
        const hasValue = optionsWithValue.includes(words[index]);
        const unset = hasValue ? words[index + 1] : words[index].replace(/^(--unset=|-u)/, "");
        unsetsRepository ||= name === "env" && /^(-u|--unset)/.test(words[index]) && unset === "GH_REPO";
        index += hasValue ? 2 : 1;
      }
      // The duration of timeout
      if (name === "timeout") index++;
    } else {
      break;
    }
  }
  return { assignments, executable: words[index] ?? "", invocationArguments: words.slice(index + 1), unsetsRepository };
}

// A command as the shell would run it. persists tells that it runs in the shell of the session itself, so that a
// change of directory there lasts; a subshell, a pipeline, a background command and a script of another shell do not.
export type Invocation = { executable: string; invocationArguments: string[]; persists: boolean };

// Every command of a command line, including the commands of a script given to a shell or to eval
export function readInvocations(text: string, persists = true): Invocation[] {
  return splitScopedCommands(text).commands.flatMap(({ words, scope, input, isolated }) => {
    const { executable, invocationArguments } = readInvocation(words);
    const persistsHere = persists && scope === 0 && !isolated;
    const scriptFlag = invocationArguments.findIndex((argument) => /^-[A-Za-z]*c[A-Za-z]*$/.test(argument));
    const isShell = shells.has(baseName(executable));
    const scripts = executable === "eval" ? [invocationArguments.join(" ")] : !isShell ? [] : scriptFlag === -1 ? input : [invocationArguments[scriptFlag + 1] ?? ""];
    const nested = scripts.flatMap((script) => readInvocations(script, persistsHere && !isShell));
    return [{ executable: baseName(executable), invocationArguments, persists: persistsHere }, ...nested];
  });
}
