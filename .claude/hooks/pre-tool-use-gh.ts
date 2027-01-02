import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { readBashCommand } from "./hook-input.ts";
import { baseName, blockClosers, blockOpeners, exportingCommands, readInvocation, shells, splitScopedCommands } from "./shell-commands.ts";

// Pre-tool-use hook for Bash commands that call gh.
// gh may read any repository and any project board, but it writes only to this repository and its board.
// The repository, the board number and the board id come from the Configuration section of the GitHub reference.
// Run `node --test .claude/hooks/tests/pre-tool-use-gh.test.ts` after changing this file.

const configurationPath = ".claude/reference/product-management/GitHub.md";

export type Configuration = { repository: string; boardNumber: string; boardId: string };

export function readConfiguration(markdown: string): Configuration | undefined {
  const boardNumber = /^DEFAULT_PROJECT=(\d+)/m.exec(markdown)?.[1];
  const repository = /^DEFAULT_REPO=(\S+)/m.exec(markdown)?.[1];
  const boardId = /^\| Project \| `(PVT_[A-Za-z0-9_-]+)`/m.exec(markdown)?.[1];
  return boardNumber && repository && boardId ? { repository, boardNumber, boardId } : undefined;
}

const readVerbs = new Set(["view", "list", "diff", "checks", "status", "watch", "download", "clone", "get", "verify", "item-list", "field-list"]);
const readGroups = new Set(["search", "browse", "status"]);

const commandsThatCreateElsewhere = new Set(["repo create", "repo fork", "gist create", "gist edit", "gist delete", "gist rename", "project create", "project copy"]);
const mutationsThatCreateElsewhere = /\b(createRepository|cloneTemplateRepository|createProjectV2|copyProjectV2)\b/;

// Keys belong to the account of the person, and a secret or variable of an organization or a user is not this repository's
const accountGroups = new Set(["ssh-key", "gpg-key"]);
const accountScopeFlags = new Set(["--org", "-o", "--user", "-u"]);
const repositoryFlags = new Set(["-R", "--repo", "--branch-repo"]);
const boardByTitleFlags = new Set(["-p", "--project", "--add-project", "--remove-project"]);

// The value of these flags is free text, which names no target whatever it contains. A short flag is a flag without
// a value in some commands, so the argument after it is free text only when it has a space in it.
const textFlags = new Set("--body --title --notes --message --description --jq --search --label --assignee --text".split(" "));
const shortTextFlags = new Set("-b -t -n -m -d -q -S -l -a".split(" "));

// The value of these flags is a number or an id of its own, so a number there is not the board number
const valueFlags = new Set("-L --limit --number --id --field-id --project-id --single-select-option-id --iteration-id --date --format".split(" "));

const apiFlagsWithValue = new Set(["-H", "--header", "-q", "--jq", "-t", "--template", "--cache", "--hostname", "-p", "--preview"]);
const apiFieldFlags = new Set(["-f", "-F", "--field", "--raw-field"]);

type ApiCall = { endpoint: string; writes: boolean; queries: string[] };

// The method, the endpoint and the GraphQL queries of a gh api call. A query counts without its strings and comments,
// so that a word in a string is not taken for an operation. A query that is read from a file, from standard input or
// from a shell expansion cannot be inspected here and counts as a mutation.
function readApiCall(apiArguments: string[]): ApiCall {
  const queries: string[] = [];
  let endpoint = "";
  let method = "";
  let hasFields = false;
  let hasMutation = false;

  const readField = (field: string) => {
    hasFields = true;
    if (!field.startsWith("query=")) return;
    const query = field.slice("query=".length);
    if (query.startsWith("@") || query.includes("SUBSTITUTION") || query.includes("EXPANSION")) {
      hasMutation = true;
      return;
    }
    const withoutStringsAndComments = query.replace(/"(\\.|[^"\\])*"/g, '""').replace(/#.*$/gm, "");
    queries.push(withoutStringsAndComments);
    // The word is the operation keyword, and not the alias of a field
    hasMutation ||= /\bmutation\b(?!\s*:)/.test(withoutStringsAndComments);
  };

  for (let index = 0; index < apiArguments.length; index++) {
    const argument = apiArguments[index];
    if (apiFlagsWithValue.has(argument)) {
      index++;
    } else if (apiFieldFlags.has(argument)) {
      readField(apiArguments[index + 1] ?? "");
      index++;
    } else if (argument === "--input" || argument.startsWith("--input=")) {
      hasFields = true;
      hasMutation = true;
      if (argument === "--input") index++;
    } else if (argument === "-X" || argument === "--method") {
      method = apiArguments[index + 1] ?? "";
      index++;
    } else if (argument.startsWith("--method=")) {
      method = argument.slice("--method=".length);
    } else if (/^(--field=|--raw-field=|-f|-F)/.test(argument)) {
      readField(argument.replace(/^(--field=|--raw-field=|-f|-F)/, ""));
    } else if (argument.startsWith("-X")) {
      method = argument.slice(2);
    } else if (!argument.startsWith("-") && endpoint === "") {
      endpoint = argument;
    }
  }

  if (endpoint === "graphql") return { endpoint, writes: hasMutation, queries };
  return { endpoint, writes: method === "" ? hasFields : method.toUpperCase() !== "GET", queries };
}

// The owner/name of an argument that is a GitHub URL or a REST path of a repository
function repositoryIn(argument: string): string | undefined {
  const match =
    /^(?:https?:\/\/|git@|ssh:\/\/git@)?(?:www\.|api\.)?github\.com[/:](?:repos\/)?([^/ ]+\/[^/ ?#]+)/.exec(argument) ?? /^\/?repos\/([^/ ]+\/[^/ ?#]+)/.exec(argument);
  return match?.[1].replace(/\.git$/, "");
}

// What decides the repository of a gh command that names none: GH_REPO of the session, and the origin remote when
// GH_REPO is not set
export type Session = { environment?: string; origin?: () => string | undefined };

// A value GH_REPO may have at a command; undefined when it is not set
type PossibleRepository = string | undefined;

// Returns why the command line is rejected, or undefined when every gh command in it may run
export function findViolation(commandText: string, configuration: Configuration, session: Session = {}): string | undefined {
  return inspectCommandLine(commandText, configuration, session.origin ?? (() => undefined), [session.environment]);
}

// repositoriesOfCaller is GH_REPO as the command that runs this command line has it, and leaveRepositories receives
// GH_REPO as this command line leaves it, which matters for eval
function inspectCommandLine(
  commandText: string,
  configuration: Configuration,
  origin: () => string | undefined,
  repositoriesOfCaller: PossibleRepository[],
  leaveRepositories?: (repositories: PossibleRepository[]) => void
): string | undefined {
  const { repository, boardNumber, boardId } = configuration;
  const owner = repository.split("/")[0];
  // Every id of one board (project, item, field) shares the characters after the first six of the project id
  const boardKey = boardId.slice("PVT_".length + 2);

  const isAnotherRepository = (name: string) => {
    const withoutHost = name.replace(/^(https?:\/\/)?github\.com\//, "");
    return withoutHost !== "{owner}/{repo}" && withoutHost.toLowerCase() !== repository.toLowerCase();
  };
  const isAnotherOwner = (name: string) => name.toLowerCase() !== owner.toLowerCase();
  const anotherRepository = (name: string) => `${name} is another repository.`;
  const anotherOwner = (name: string) => `A project board of ${name} is not the board of this repository.`;

  // The values GH_REPO may have after the earlier commands of the same scope, or of a scope around it. A command that
  // runs only on a condition adds a value; any other command replaces them.
  const { commands, parents } = splitScopedCommands(commandText);
  const repositoriesOfScope = new Map<number, PossibleRepository[]>();
  const inheritedRepositories = (scope: number): PossibleRepository[] =>
    scope === -1 ? repositoriesOfCaller : (repositoriesOfScope.get(scope) ?? inheritedRepositories(parents[scope]));
  const assignedRepository = (words: string[]) => words.findLast((word) => word.startsWith("GH_REPO="))?.slice("GH_REPO=".length);
  let blockDepth = 0;

  for (const { words, scope, input, isolated, conditional } of commands) {
    if (blockOpeners.has(words[0])) blockDepth++;
    if (blockClosers.has(words[0])) blockDepth = Math.max(0, blockDepth - 1);
    const runsOnCondition = conditional || blockDepth > 0;
    const { assignments, executable, invocationArguments, unsetsRepository } = readInvocation(words);

    const keepRepositories = (repositories: PossibleRepository[]) => {
      if (!isolated) repositoriesOfScope.set(scope, runsOnCondition ? [...new Set([...inheritedRepositories(scope), ...repositories])] : repositories);
    };

    // An assignment on its own, an export or an unset lasts for the commands after it in this scope
    const lasting = executable === "" ? assignedRepository(assignments) : exportingCommands.has(executable) ? assignedRepository(invocationArguments) : undefined;
    const unsets = invocationArguments.includes("GH_REPO") && (executable === "unset" || (executable === "export" && invocationArguments.includes("-n")));
    if (lasting !== undefined) keepRepositories([lasting]);
    if (unsets) keepRepositories([undefined]);

    const ownRepository = assignedRepository(assignments);
    const commandRepositories = ownRepository !== undefined ? [ownRepository] : unsetsRepository ? [undefined] : inheritedRepositories(scope);

    // A script given to a shell or to eval is a command line of its own, which inherits GH_REPO
    const scriptFlag = invocationArguments.findIndex((argument) => /^-[A-Za-z]*c[A-Za-z]*$/.test(argument));
    const isEval = executable === "eval";
    const scripts = isEval ? [invocationArguments.join(" ")] : !shells.has(baseName(executable)) ? [] : scriptFlag === -1 ? input : [invocationArguments[scriptFlag + 1] ?? ""];
    for (const script of scripts) {
      const violation = inspectCommandLine(script, configuration, origin, commandRepositories, isEval ? keepRepositories : undefined);
      if (violation !== undefined) return violation;
    }

    if (executable !== "gh" && !executable.endsWith("/gh")) continue;

    // The group and the verb are the first two arguments that are not a repository flag or its value
    const positionals = invocationArguments.filter((argument, index) => !argument.startsWith("-") && !repositoryFlags.has(invocationArguments[index - 1]));
    const [group = "", verb = ""] = positionals;
    const apiCall = group === "api" ? readApiCall(invocationArguments.slice(1)) : undefined;
    const writes = apiCall?.writes ?? (group !== "" && !readGroups.has(group) && !readVerbs.has(verb));
    if (!writes) continue;

    const isRestCall = apiCall !== undefined && apiCall.endpoint !== "graphql";
    const createsElsewhere = apiCall?.queries.some((query) => mutationsThatCreateElsewhere.test(query)) || commandsThatCreateElsewhere.has(`${group} ${verb}`);
    if (createsElsewhere) return "A new repository, gist or project board is outside this repository.";
    if (isRestCall && repositoryIn(apiCall.endpoint) === undefined) return `${apiCall.endpoint} is not a path of this repository.`;
    if (accountGroups.has(group)) return "A key of the account is outside this repository.";

    // gh repo <verb> <repository> and gh issue transfer <issue> <repository> take the repository as an argument
    const takesRepositoryArgument = group === "repo" || `${group} ${verb}` === "issue transfer";
    const takesAccountScope = group === "secret" || group === "variable";
    const takesBoardTitle = group === "issue" || group === "pr";

    let previous = "";
    let hasBoardNumber = false;
    let hasBoardOwner = false;
    // A repository flag or a URL wins over GH_REPO, a path with the repository written out does not use it, and a
    // board has an owner instead
    let namesRepository = group === "project" || (isRestCall && !apiCall.endpoint.includes("{"));
    for (const argument of invocationArguments) {
      const flag = previous;
      // The value of a flag is not the flag of the argument after it
      const isValue = textFlags.has(flag) || valueFlags.has(flag) || repositoryFlags.has(flag) || apiFieldFlags.has(flag) || flag === "--owner";
      previous = isValue ? "" : argument;
      // Free text names no target, whatever it contains. The fields of a REST call are text too: its target is the path.
      if (textFlags.has(flag) || textFlags.has(argument.split("=")[0]) || (shortTextFlags.has(flag) && /\s/.test(argument))) continue;
      if (isRestCall && (apiFieldFlags.has(flag) || /^(-[fF].|--(raw-)?field=)/.test(argument))) continue;

      const attachedFlag = /^(--repo=|--branch-repo=|-R(?=.))/.exec(argument)?.[0];
      const namedByFlag = repositoryFlags.has(flag) ? argument : attachedFlag !== undefined ? argument.slice(attachedFlag.length) : undefined;
      if (namedByFlag !== undefined && isAnotherRepository(namedByFlag)) return anotherRepository(namedByFlag);
      namesRepository ||= namedByFlag !== undefined;

      if (takesAccountScope && (accountScopeFlags.has(argument.split("=")[0]) || /^-o./.test(argument))) {
        return "A secret or variable of an organization or a user is outside this repository.";
      }
      if (takesBoardTitle && (boardByTitleFlags.has(argument.split("=")[0]) || /^-p./.test(argument))) {
        return `A board named by its title is not checked; add to the board with gh project item-add ${boardNumber} --owner ${owner}.`;
      }

      if (group === "project") {
        const boardOwner = flag === "--owner" ? argument : argument.startsWith("--owner=") ? argument.slice("--owner=".length) : undefined;
        if (boardOwner !== undefined && isAnotherOwner(boardOwner)) return anotherOwner(boardOwner);
        hasBoardOwner ||= boardOwner !== undefined;
      }

      const foreignId = argument.match(/PVT[A-Z]*_[A-Za-z0-9_-]+/g)?.find((id) => !id.includes(boardKey));
      if (foreignId !== undefined) return `${foreignId} is an id of another project board.`;

      if (valueFlags.has(flag)) continue;

      const isBareRepository = takesRepositoryArgument && /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/.test(argument);
      const named = repositoryIn(/^--[a-z-]+=/.test(argument) ? argument.slice(argument.indexOf("=") + 1) : argument) ?? (isBareRepository ? argument : undefined);
      if (named !== undefined && isAnotherRepository(named)) return anotherRepository(named);
      namesRepository ||= named !== undefined && named !== "{owner}/{repo}";
      // The board number is the one number of a gh project command that is not the value of a flag
      if (group === "project" && /^\d+$/.test(argument)) {
        if (argument !== boardNumber) return `Project board ${argument} is not the board of this repository.`;
        hasBoardNumber = true;
      }
    }

    const defaultRepository = namesRepository ? undefined : commandRepositories.map((possible) => possible ?? origin()).find((possible) => possible !== undefined && isAnotherRepository(possible));
    if (defaultRepository !== undefined) return `GH_REPO or the origin remote may be ${defaultRepository} here, so this command would write there.`;
    // Without an owner gh takes the board with this number of the person who is signed in
    if (hasBoardNumber && !hasBoardOwner) return `Project board ${boardNumber} needs --owner ${owner}.`;
  }

  const left = repositoriesOfScope.get(0);
  if (left !== undefined) leaveRepositories?.(left);
  return undefined;
}

function readConfigurationFile(): Configuration | undefined {
  try {
    return readConfiguration(readFileSync(configurationPath, "utf8"));
  } catch {
    return undefined;
  }
}

function readOriginRepository(): string | undefined {
  try {
    return repositoryIn(execFileSync("git", ["remote", "get-url", "origin"], { encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] }).trim());
  } catch {
    return undefined;
  }
}

if (import.meta.main) {
  const commandText = readBashCommand();
  const configuration = commandText === undefined ? undefined : readConfigurationFile();
  const session: Session = { environment: process.env.GH_REPO || undefined, origin: readOriginRepository };
  const violation = commandText !== undefined && configuration !== undefined ? findViolation(commandText, configuration, session) : undefined;

  if (violation !== undefined && configuration !== undefined) {
    const owner = configuration.repository.split("/")[0];
    console.error(
      `❌ ${violation} gh writes only to ${configuration.repository} and project board ${configuration.boardNumber} of ${owner} (see ${configurationPath}). Reading elsewhere is allowed.`
    );
    process.exit(2);
  }
}
