import assert from "node:assert/strict";
import { describe, test } from "node:test";
import { type Configuration, type Session, findViolation, readConfiguration, splitCommands } from "../pre-tool-use-gh.ts";

// Run with `node --test .claude/hooks/tests/`. The configuration is fixed here, so the cases do not depend on the
// values in the GitHub reference.
const configuration: Configuration = { repository: "example-owner/example-repository", boardNumber: "12", boardId: "PVT_kwDOA1b2c3d4Eeee" };

const groups: { name: string; allowed: string[]; rejected: string[] }[] = [
  {
    name: "Board number",
    allowed: [
      "gh project item-add 12 --owner example-owner --url https://github.com/example-owner/example-repository/issues/96 --format json --jq .id",
      "gh project item-list 12 --owner example-owner --limit 200 --format json",
      "gh project view 6 --owner example-owner --format json",
      "gh project list --owner example-owner --limit 30",
      "gh project item-list 12 --owner someone-else",
      "gh project item-list 12 --owner Example-Owner",
      `gh project item-list 12 --owner example-owner --format json | jq ".items | length" | head -5`,
      "gh project item-edit --project-id PVT_kwDOA1b2c3d4Eeee --id PVTI_lADOA1b2c3d4EeeezgAAAA1 --field-id PVTSSF_lADOA1b2c3d4EeeezgCCCC1 --single-select-option-id 0a1b2c3d"
    ],
    rejected: [
      "gh project item-add 6 --owner example-owner --url https://github.com/example-owner/example-repository/issues/96",
      `item=$(gh project item-add 6 --owner example-owner --url $url --format json --jq .id 2>&1); echo "item=$item"`,
      "gh project item-add --owner example-owner 6 --url $url"
    ]
  },
  {
    name: "Board ids",
    allowed: [
      `gh api graphql -f query='mutation { updateProjectV2ItemFieldValue(input: { projectId: "PVT_kwDOA1b2c3d4Eeee", itemId: "PVTI_lADOA1b2c3d4EeeezgAAAA1", fieldId: "PVTMSF_lADOA1b2c3d4EeeezgCCCC2", value: { multiSelectOptionIds: ["4e5f6a7b"] } }) { projectV2Item { id } } }'`,
      `gh api graphql -f query='query { organization(login: "example-owner") { projectV2(number: 12) { id } } }'`,
      `gh api graphql -f query='query { organization(login: "example-owner") { projectV2(number: 6) { id } } }'`,
      `gh api graphql -f query='query { node(id: "PVTIF_lADOA1b2c3d4EeeezgCCCC3") { ... on ProjectV2IterationField {
  configuration { iterations { id title startDate duration } } } } }'`
    ],
    rejected: [
      "gh project item-delete 12 --owner example-owner --id PVTI_lADOA1b2c3d4FfffzgBBBB1",
      "gh project item-edit --project-id PVT_kwDOA1b2c3d4Ffff --id PVTI_lADOA1b2c3d4FfffzgBBBB1 --field-id PVTSSF_x --single-select-option-id 0a1b2c3d",
      `gh api graphql -f query='mutation { updateProjectV2ItemFieldValue(input: { projectId: "PVT_kwDOA1b2c3d4Eeee", itemId: "PVTI_lADOA1b2c3d4FfffzgBBBB1", fieldId: "PVTMSF_lADOA1b2c3d4EeeezgCCCC2", value: { multiSelectOptionIds: ["4e5f6a7b"] } }) { projectV2Item { id } } }'`
    ]
  },
  {
    name: "Repository",
    allowed: [
      "gh issue view 94 --json title,body",
      `gh issue create --title "A title" --body-file /private/tmp/body.md --assignee @me`,
      "gh issue view 94 --repo example-owner/example-repository",
      `gh api repos/{owner}/{repo}/issues/59/sub_issues -F sub_issue_id="$(gh api repos/{owner}/{repo}/issues/96 --jq .id)"`,
      "gh api repos/example-owner/example-repository/pulls/92/comments --paginate",
      "gh issue list --repo=someone/other",
      "GH_REPO=someone/other gh issue list",
      "gh api repos/someone/other/releases/latest",
      "gh pr view https://github.com/someone/other/pull/3",
      "gh repo view someone/other",
      "gh api \\\n  repos/someone/other/issues",
      `gh search issues "analyzer" --repo dotnet/roslyn --limit 5`,
      "gh release list --repo dotnet/roslyn --limit 5",
      `gh api graphql -f query='query { repository(owner: "dotnet", name: "roslyn") { issue(number: 1) { title } } }'`,
      `gh api graphql -f query='query { node(id: "PVT_kwDOA1b2c3d4Ffff") { ... on ProjectV2 { title } } }'`,
      "gh project item-list 6 --owner someone-else --format json"
    ],
    rejected: [
      "gh issue create --repo someone/other --title x --body y",
      "gh issue create -R someone/other --title x --body y",
      "gh api repos/someone/other/issues -f title=x",
      "git status && gh issue comment 3 --repo someone/other --body x",
      "gh api \\\n  repos/someone/other/issues -f title=x",
      "gh project item-add 12 --owner someone-else --url $url",
      "gh project close 6 --owner example-owner",
      "gh pr merge 3 --repo someone/other",
      "gh workflow run x.yml -R someone/other"
    ]
  },
  {
    name: "Upstream repository",
    allowed: [
      "gh pr view 1234 --repo platformplatform/PlatformPlatform --json title,body,commits,files,baseRefName,mergedAt,url",
      `gh pr list --repo platformplatform/PlatformPlatform --state merged --search "merged:>=2026-01-01" --limit 1000 --json number,title,mergedAt`,
      `gh api repos/platformplatform/PlatformPlatform/pulls/1234/files --paginate --jq ".[].filename"`,
      `gh api "repos/platformplatform/PlatformPlatform/contents/README.md?ref=main"`,
      "gh pr diff 1234 --repo platformplatform/PlatformPlatform",
      "gh api -X GET repos/platformplatform/PlatformPlatform/pulls -f state=closed"
    ],
    rejected: [
      "gh issue create --repo platformplatform/PlatformPlatform --title x --body y",
      "gh pr comment 1234 --repo platformplatform/PlatformPlatform --body x",
      "gh api repos/platformplatform/PlatformPlatform/issues -f title=x",
      "gh api -X POST repos/platformplatform/PlatformPlatform/issues/1/comments --input body.json",
      "gh api --method DELETE repos/platformplatform/PlatformPlatform/issues/comments/1"
    ]
  },
  {
    name: "Flags, pipes and commands that create something elsewhere",
    allowed: [
      `gh api repos/someone/other/issues --jq ".[] | .title" -X GET -f state=open`,
      "gh project item-add 12 --owner example-owner --url $url --limit 6",
      "gh gist view abc123",
      "gh issue list --json number | jq length",
      `number=$(gh issue list --json number --jq ".[0].number") && gh issue comment $number --body-file body.md`
    ],
    rejected: [
      "gh issue view 1 --json body --jq .body | gh issue create -R someone/other --title x --body-file -",
      "gh api repos/someone/other/issues -ftitle=x",
      "gh api repos/someone/other/issues --field=title=x",
      "gh api repos/someone/other/issues/1 -XPATCH",
      "gh project item-archive --undo 6 --owner example-owner --id x",
      "gh project item-edit --clear 6",
      `gh project create --owner example-owner --title "Another board"`,
      "gh project copy 12 --source-owner example-owner --target-owner example-owner --title x",
      "gh repo create another-repository --private",
      "gh repo fork",
      "gh gist create notes.md"
    ]
  },
  {
    name: "Quoting, attached flag values and arguments over several lines",
    allowed: [
      `gh issue create --title x --body "$(gh issue view 1 --repo someone/other --json body --jq .body)"`,
      `gh project item-add "12" --owner "example-owner" --url https://github.com/example-owner/example-repository/issues/97`,
      "export GH_REPO=someone/other; gh issue list",
      `gh api -f query='query { node(id: "PVT_kwDOA1b2c3d4Ffff") { id } }' graphql`,
      "gh api 'repos/example-owner/example-repository' --method PATCH -f description=test",
      `gh api graphql -f query='query { node(id: "PVT_kwDOA1b2c3d4Ffff") { id } }'; gh issue create --title test --body test`,
      `gh issue comment 5 --body "See https://github.com/someone/other/issues/3 for the cause"`,
      `cat > body.md <<'EOF'
It doesn't matter what gh issue create -R someone/other says in a file
EOF
gh issue create --title x --body-file body.md`,
      "gh issue list 2>&1 | head -5",
      `git commit -m "Describe the gh restriction" # gh issue create -R someone/other`
    ],
    rejected: [
      "gh issue create --title 'A; B' --body test --repo someone/other",
      `gh issue create --body "first line
second line" --repo someone/other`,
      "gh api repos/someone/other/issues -XPOST",
      "gh issue create --repo someone/other --title 'Document gh pr view usage' --body hello",
      `gh issue create --repo someone/other --body "$(gh issue view 1 --json body --jq .body)"`,
      `gh project item-add "13" --owner example-owner --url https://github.com/example-owner/example-repository/issues/97`,
      "gh issue create -Rsomeone/other --title test --body test",
      "export GH_REPO=someone/other; gh issue create --title test --body test",
      `GH_REPO=someone/other
gh issue create --title test --body test`,
      "gh project item-add 12 --owner example-owner --url https://github.com/someone/other/issues/3",
      `cat > body.md <<EOF
It doesn't matter
EOF
gh issue create --title x --body-file body.md -R someone/other`,
      "gh issue create --title x --body y 2>&1 -R someone/other",
      "echo $(gh issue create -R someone/other --title x --body y)",
      "x=`gh issue close 3 -R someone/other`"
    ]
  },
  {
    name: "Not gh, or gh only mentioned in text",
    allowed: [
      "git log --oneline -5",
      "curl -s https://api.github.com/repos/someone/other/releases/latest",
      `grep -rn "gh project item-add" .claude`,
      "git clone https://github.com/someone/other.git /private/tmp/other"
    ],
    rejected: []
  },
  {
    name: "Other ways to reach gh or to name a target",
    allowed: [
      "/opt/homebrew/bin/gh issue list --repo someone/other",
      "gh issue create --repo github.com/example-owner/example-repository --title x --body y",
      "gh issue create --repo https://github.com/example-owner/example-repository --title x --body y",
      "gh pr --repo someone/other view 3",
      "gh issue create --title x --body y --label $((1 + 2))",
      "gh secret set TOKEN --body value",
      "gh secret list --org someone",
      `gh api graphql -f query='query($owner: String!) { repository(owner: $owner, name: "x") { id } }' -f owner=someone`
    ],
    rejected: [
      "/opt/homebrew/bin/gh issue create --repo someone/other --title x --body y",
      "gh issue --repo someone/other create --title x --body y",
      "gh project item-add 12 --owner example-owner --url=https://github.com/someone/other/issues/3",
      "gh issue transfer 5 someone/other",
      "gh issue create --title $((1 + 2)) --body y --repo someone/other",
      "gh issue create --body-file <(echo text) --repo someone/other",
      `gh api graphql -f query="$(cat mutation.graphql)" -f id=PVTI_lADOA1b2c3d4FfffzgBBBB1`,
      "gh secret set TOKEN --org someone --body value",
      "gh variable set NAME --org someone --body value",
      "gh secret set TOKEN --user --body value",
      "gh ssh-key add key.pub",
      "gh gpg-key add key.asc"
    ]
  },
  {
    name: "Here-documents, redirections, scope and text that only looks like a target",
    allowed: [
      "cat <<'EOF'\n$(gh issue create --repo someone/other --title x --body y)\nEOF",
      "printf '%s\\n' gh issue create -R someone/other",
      "echo GH_REPO=someone/other; gh issue create --title x --body y",
      "(GH_REPO=someone/other); gh issue create --title x --body y",
      "gh issue comment 5 --body '--repo=someone/other'",
      "gh issue comment 5 --body=--repo=someone/other",
      "gh issue comment 5 --body 'The id PVT_kwDOA1b2c3d4Ffff belongs to another board'",
      `gh api graphql -f query='query { mutation: node(id: "PVT_kwDOA1b2c3d4Ffff") { id } }'`,
      `gh api graphql -f query='query { node(id: "PVT_kwDOA1b2c3d4Ffff") { title } } # no mutation here'`,
      "gh project item-add 12 --owner example-owner --url $url 2>/dev/null",
      "gh repo edit --description 'someone/other is the upstream'",
      "timeout 30 gh issue list --repo someone/other"
    ],
    rejected: [
      "cat <<EOF\n$(gh issue create --repo someone/other --title x --body y)\nEOF",
      "cat <<\tEOF\ntext\nEOF\ngh issue create -R someone/other --title x --body y",
      "cat <<'END BODY'\nplain text\nEND BODY\ngh issue create --repo someone/other --title x --body y",
      "gh>log issue create --repo someone/other --title x --body y",
      "export GH_REPO=someone/other; (GH_REPO=example-owner/example-repository); gh issue create --title x --body y",
      "gh repo delete --yes someone/other",
      "gh repo edit --description text someone/other",
      `gh api graphql -f query='mutation { deleteProjectV2Item(input: { projectId: "PVT_kwDOA1b2c3d4Ffff", itemId: "x" }) { deletedItemId } }'`,
      "gh project item-edit --id PVTI_lADOA1b2c3d4FfffzgBBBB1 --project-id PVT_kwDOA1b2c3d4Eeee --field-id x --text y",
      `bash -c "gh issue create --repo someone/other --title x --body y"`,
      `eval "gh issue create --repo someone/other --title x --body y"`,
      "timeout 30 gh issue create --repo someone/other --title x --body y",
      "xargs -n 1 gh issue close --repo someone/other",
      "env GH_REPO=someone/other gh issue create --title x --body y"
    ]
  },
  {
    name: "Scripts, inherited variables, flags without a value and writes that name no repository",
    allowed: [
      "bash -lc 'gh issue create --title x --body y'",
      "bash <<'EOF'\ngh issue list --repo someone/other\nEOF",
      "cat <<'EOF'\ngh issue create --repo someone/other --title x --body y\nEOF",
      "gh api -X POST repos/example-owner/example-repository/issues/59/sub_issues -F sub_issue_id=1",
      "gh api -X POST /repos/{owner}/{repo}/issues/5/comments -f body=x",
      "gh api orgs/someone/repos",
      "gh browse --repo someone/other",
      "gh attestation verify file --repo someone/other",
      "gh variable get NAME --org someone",
      "gh pr create -t 'See someone/other for details' -b 'https://github.com/someone/other has the same'",
      "gh issue create -t 'Use PVT_kwDOA1b2c3d4Ffff as an example' -b y",
      "noglob gh issue list --repo someone/other",
      "echo $'it\\'s' ; gh issue list --repo someone/other",
      "gh project item-add 12 --owner example-owner --url https://github.com/example-owner/example-repository/issues/5",
      "gh project item-edit --project-id PVT_kwDOA1b2c3d4Eeee --id PVTI_lADOA1b2c3d4EeeezgAAAA1 --field-id PVTSSF_lADOA1b2c3d4EeeezgCCCC1 --number 5"
    ],
    rejected: [
      "bash -lc 'gh issue create --repo someone/other --title x --body y'",
      "GH_REPO=someone/other bash -c 'gh issue create --title x --body y'",
      "export GH_REPO=someone/other; eval 'gh issue create --title x --body y'",
      "bash <<'EOF'\ngh issue create --repo someone/other --title x --body y\nEOF",
      "cat <<'EOF' | sh\ngh issue create --repo someone/other --title x --body y\nEOF",
      "(cat <<EOF)\nit's text\nEOF\ngh issue create --repo someone/other --title x --body y",
      "echo $'it\\'s' ; gh issue create --repo someone/other --title x --body y",
      "noglob gh issue create --repo someone/other --title x --body y",
      "gh pr create -d --repo=someone/other --title x --body y",
      "gh pr review -a https://github.com/someone/other/pull/1",
      "gh pr merge -m --repo=someone/other 5",
      "gh repo edit --template someone/other",
      "gh api -X POST orgs/someone/repos -f name=x",
      "gh api user/repos -f name=x",
      "gh api -X PATCH repositories/123/issues/1 -f state=closed",
      "gh api -X POST gists -f description=x",
      "gh repo delete git@github.com:someone/other.git --yes",
      "gh issue develop 5 --branch-repo someone/other",
      "gh issue create --title x --body y --project 'Another board'",
      "gh pr edit 5 --add-project 'Another board'",
      "gh project item-add 12 --url https://github.com/example-owner/example-repository/issues/5",
      `gh api graphql -f query='mutation { createRepository(input: { name: "x", visibility: PRIVATE }) { repository { id } } }'`,
      `gh api graphql -f query='mutation { createProjectV2(input: { ownerId: "x", title: "y" }) { projectV2 { id } } }'`
    ]
  },
  {
    name: "Wrappers with options, pipelines, arithmetic and text that follows text",
    allowed: [
      "printf '%s\\n' 3 | xargs -I ITEM gh issue close ITEM",
      "env -u GH_REPO gh issue close 3",
      "/usr/bin/env gh issue list --repo someone/other",
      "timeout -s KILL 30 gh issue close 3",
      "echo $(( $(gh issue list --repo someone/other | wc -l) + 1 ))",
      "GH_REPO=someone/other | cat; gh issue create --title x --body y",
      "GH_REPO=someone/other & gh issue create --title x --body y",
      "gh issue create --title '--body' --body x",
      "gh api repos/example-owner/example-repository/issues -f title='Discuss PVT_kwDOA1b2c3d4Ffff' -f body=x",
      "gh api repos/example-owner/example-repository/issues -ftitle=PVT_kwDOA1b2c3d4Ffff --field body=https://github.com/someone/other"
    ],
    rejected: [
      "printf '%s\\n' 3 | xargs -I ITEM gh issue close ITEM --repo someone/other",
      "env -u GH_REPO gh issue close 3 --repo someone/other",
      "/usr/bin/env gh issue close 3 --repo someone/other",
      "sudo -u someone gh issue close 3 --repo someone/other",
      "timeout -s KILL 30 gh issue close 3 --repo someone/other",
      "nice -n 5 gh issue close 3 --repo someone/other",
      "/bin/bash -c 'gh issue close 3 --repo someone/other'",
      "echo $(( $(gh issue close 3 --repo someone/other >/dev/null; echo 0) + 1 ))",
      "export GH_REPO=someone/other; GH_REPO=example-owner/example-repository | cat; gh issue create --title x --body y",
      "export GH_REPO=someone/other; GH_REPO=example-owner/example-repository & gh issue create --title x --body y",
      "GH_REPO=someone/other && gh issue create --title x --body y",
      "eval 'export GH_REPO=someone/other'; gh issue create --title x --body y",
      "gh issue create --title '--body' --repo=someone/other --body x",
      "gh issue create --title --id --repo=someone/other --body x",
      `gh api graphql -f query='mutation($id: ID!) { deleteProjectV2Item(input: { projectId: $id, itemId: "x" }) { deletedItemId } }' -f id=PVT_kwDOA1b2c3d4Ffff`,
      "gh api -f title=x repos/someone/other/issues"
    ]
  },
  {
    name: "Expansions, conditions, unset variables and flags in other forms",
    allowed: [
      "g''h issue list --repo someone/other",
      "printf '%s\\n' 3 | xargs --max-args 1 gh issue close",
      `gh api graphql -f query='query($name: String!) { repository(owner: "someone", name: $name) { id } }' -f name=mutation`,
      `gh api graphql -fquery='query($name: String!) { repository(owner: "someone", name: $name) { id } }' -fname=mutation --field other=mutation`,
      `gh api graphql -f query='mutation { updateProjectV2(input: { projectId: "PVT_kwDOA1b2c3d4Eeee", title: "createRepository" }) { projectV2 { id } } }'`,
      "gh secret set TOKEN --body '--org=someone'",
      "export GH_REPO=someone/other; unset GH_REPO; gh issue close 3",
      "false && export GH_REPO=someone/other; gh issue list",
      "bash -ce 'gh issue create --title x --body y'"
    ],
    rejected: [
      "g''h issue create --repo someone/other --title x --body y",
      "printf '%s\\n' 3 | xargs --max-args 1 gh issue close --repo someone/other",
      `gh api graphql -f query="$query" -f id=PVT_kwDOA1b2c3d4Ffff`,
      "gh api graphql -f query=${query} -f id=PVT_kwDOA1b2c3d4Ffff",
      "export GH_REPO=someone/other; false && export GH_REPO=example-owner/example-repository; gh issue comment 5 --body x",
      "export GH_REPO=someone/other; true || GH_REPO=example-owner/example-repository; gh issue comment 5 --body x",
      "export GH_REPO=someone/other; if false; then export GH_REPO=example-owner/example-repository; fi; gh issue comment 5 --body x",
      "if true; then\n  export GH_REPO=someone/other\nfi\ngh issue comment 5 --body x",
      "bash -ce 'gh issue create --repo someone/other --title x --body y'",
      "gh secret set TOKEN --body x --org=someone",
      "gh secret set TOKEN -osomeone",
      "gh issue develop 5 --branch-repo=someone/other",
      `gh issue create -p"Another board" --title x --body y`
    ]
  }
];

for (const group of groups) {
  describe(group.name, () => {
    for (const command of group.allowed) {
      test(`allows ${command}`, () => assert.equal(findViolation(command, configuration), undefined));
    }
    for (const command of group.rejected) {
      test(`rejects ${command}`, () => assert.notEqual(findViolation(command, configuration), undefined));
    }
  });
}

describe("Default repository of the session", () => {
  const thisRepository = "Example-Owner/example-repository";
  const cases: { name: string; session: Session; allowed: string[]; rejected: string[] }[] = [
    {
      name: "GH_REPO is another repository",
      session: { environment: "someone/other", origin: () => thisRepository },
      allowed: [
        "gh issue list",
        "gh issue create --repo example-owner/example-repository --title x --body y",
        "GH_REPO=example-owner/example-repository gh issue create --title x --body y",
        "gh api -X POST repos/example-owner/example-repository/issues/5/comments -f body=x",
        "gh project item-add 12 --owner example-owner --url https://github.com/example-owner/example-repository/issues/5",
        "gh issue close https://github.com/example-owner/example-repository/issues/3",
        "gh repo edit example-owner/example-repository --description x",
        "unset GH_REPO; gh issue create --title x --body y",
        "env -u GH_REPO gh issue create --title x --body y"
      ],
      rejected: ["gh issue create --title x --body y", "gh api -X POST repos/{owner}/{repo}/issues/5/comments -f body=x", "bash -c 'gh pr comment 5 --body x'"]
    },
    {
      name: "GH_REPO is this repository and the origin remote is another",
      session: { environment: thisRepository, origin: () => "someone/other" },
      allowed: ["gh issue create --title x --body y", "gh api -X POST repos/{owner}/{repo}/issues/5/comments -f body=x", "bash -c 'gh pr comment 5 --body x'"],
      rejected: [
        "unset GH_REPO; gh issue close 3",
        "export -n GH_REPO; gh issue close 3",
        "env -u GH_REPO gh issue close 3",
        "env --unset=GH_REPO gh issue close 3",
        "true && unset GH_REPO; gh issue close 3",
        "eval 'unset GH_REPO'; gh issue close 3"
      ]
    },
    {
      name: "GH_REPO is not set and the origin remote is another repository",
      session: { origin: () => "someone/other" },
      allowed: ["gh issue list", "gh issue close 3 --repo example-owner/example-repository", "export GH_REPO=example-owner/example-repository; gh issue close 3"],
      rejected: ["gh issue close 3", "(unset GH_REPO); gh issue close 3"]
    }
  ];

  for (const { name, session, allowed, rejected } of cases) {
    describe(name, () => {
      for (const command of allowed) {
        test(`allows ${command}`, () => assert.equal(findViolation(command, configuration, session), undefined));
      }
      for (const command of rejected) {
        test(`rejects ${command}`, () => assert.notEqual(findViolation(command, configuration, session), undefined));
      }
    });
  }
});

describe("Configuration", () => {
  test("reads the repository, the board number and the board id", () => {
    const markdown = "DEFAULT_PROJECT=12   # the board\nDEFAULT_REPO=example-owner/example-repository   # the repository\n\n| Project | `PVT_kwDOA1b2c3d4Eeee` |\n";
    assert.deepEqual(readConfiguration(markdown), configuration);
  });

  test("is undefined when a value is missing", () => {
    assert.equal(readConfiguration("DEFAULT_PROJECT=12\n"), undefined);
  });
});

describe("Splitting a command line", () => {
  test("keeps a quoted argument together and removes the quotes", () => {
    assert.deepEqual(splitCommands(`gh issue create --title 'A; B' --body "two words"`), [["gh", "issue", "create", "--title", "A; B", "--body", "two words"]]);
  });

  test("makes a command substitution a command of its own", () => {
    assert.deepEqual(splitCommands('echo "$(gh issue view 1)" done'), [["gh", "issue", "view", "1"], ["echo", "SUBSTITUTION", "done"]]);
  });

  test("leaves a redirection and its target out of the arguments", () => {
    assert.deepEqual(splitCommands("gh>log issue list 2>&1 >> 'a file' --limit 5"), [["gh", "issue", "list", "--limit", "5"]]);
  });

  test("reads the substitutions of a here-document without a quoted delimiter", () => {
    assert.deepEqual(splitCommands("cat <<EOF\ntext $(git status)\nEOF"), [["cat"], ["git", "status"]]);
  });

  test("skips the body of a here-document", () => {
    assert.deepEqual(splitCommands("cat > file <<'EOF'\nit's text\nEOF\ngit status"), [["cat"], ["git", "status"]]);
  });
});
