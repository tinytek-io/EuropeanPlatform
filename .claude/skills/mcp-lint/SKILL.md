---
name: mcp-lint
description: Lint the tool schemas the local MCP endpoint publishes with the MCP Inspector's schema linter, via the developer CLI. Use after adding or changing a tool that carries [McpServerToolType], or a parameter of one, before opening a pull request.
---

# MCP Lint

```bash
dotnet run --project developer-cli -- mcp-lint [--server-url <url>]
```

Use `developer-cli` exactly as written - do not expand to an absolute worktree path.

Runs the pinned MCP Inspector's command-line mode (`--method tools/list --strict`) against this checkout's `/mcp` endpoint. The Inspector lints every published tool's `inputSchema` and `outputSchema` for portability problems, such as a `type` array or a schema with no validation keyword, which some AI clients reject. The command prints each finding with its schema path, the issue, and a suggested fix, and fails on any finding. Warnings fail it as well as errors.

- `--server-url <url>` - lint another MCP endpoint (default: this checkout's local endpoint)

## Requirements

- Aspire must be running with the backend change, so restart it with the **aspire-restart** skill after changing a tool. The command trusts the development certificate through the PEM the AppHost exports on start.
- The Inspector must hold a sign-in for this checkout. The command reuses the one the Inspector's web client stored and never starts a sign-in itself. When it reports that there is no usable sign-in, ask the user to connect once through the **mcp-inspector** skill. The stored refresh token keeps it working until the database is reset or the token expires.

## When it fails

Change the tool's parameter types when a finding comes from one tool's signature. When the same finding comes from how the SDK generates every schema, fix it once where the MCP server is configured (`application/account/Core/Features/McpServer`) rather than per tool.
