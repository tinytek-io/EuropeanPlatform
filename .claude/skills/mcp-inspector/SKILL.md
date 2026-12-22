---
name: mcp-inspector
description: Test the local MCP endpoint and its OAuth flow with the MCP Inspector, which runs as the `mcp-inspector` resource in the Aspire dashboard. Use for "test the MCP endpoint locally", "connect an MCP client", "try the AI client sign-in and consent flow", or an error at the authorize step after the local database was reset.
---

# Test the Local MCP Endpoint With the MCP Inspector

The [MCP Inspector](https://modelcontextprotocol.io/docs/tools/inspector) is the protocol's reference test client. It runs the whole OAuth flow (discovery, dynamic client registration, sign-in, consent, token exchange, refresh) and shows each step, then lists and calls the tools.

## Run It

The AppHost defines an `mcp-inspector` resource that starts only on demand:

1. In the Aspire dashboard, start **mcp-inspector**. The first start downloads the pinned Inspector with `npx`.
2. Open its **MCP Inspector** link. The Inspector lists this checkout's endpoint, `https://app.dev.localhost:<base port>/mcp`.
3. Switch the server on to connect. The Inspector sends the browser to the sign-in page; log in and choose **Allow access** on the consent page. Then open **Tools** to list and call the tools.

The Inspector keeps its sign-in, so the next connection goes straight through until the refresh token expires.

Each checkout gets its own Inspector. Its web port is base port + 18 (`PortAllocation.McpInspector`), so its OAuth callback and registered client are per checkout too, and its OAuth state lives in this checkout's `.workspace/mcp-inspector`. Tokens are kept in the operating system's keychain when there is one. The AppHost hands the Inspector the development certificate as PEM through `NODE_EXTRA_CA_CERTS`, because the Inspector runs on Node, which does not trust the self-signed certificate.

## The Account Must Allow It

An account allows no AI client until an owner chooses. The Inspector registers itself and redirects to the user's own machine, so it has proven no identity and counts as one of the other AI clients. Until an owner allows them, the consent page says the account does not allow the client and **Allow access** is disabled.

As an account owner, open `/account/settings` and turn on **Other AI clients** under **AI clients**.

The consent page is shown on every sign-in: an approval is remembered only for an assistant whose identity is proven by its own web callback.

## After a Database Reset

The Inspector reuses the client it registered, which no longer exists, so the authorize step fails. Choose **Clear OAuth** on the server's card in the Inspector, then connect again; it registers a new client.

## Lint the Tool Schemas

Once the Inspector has connected, the **mcp-lint** skill reuses its sign-in to lint every published tool schema from the command line.

## Not Covered

The Inspector is a local client. A hosted assistant's connector runs in the cloud and cannot reach `app.dev.localhost`; that path needs a public URL.
