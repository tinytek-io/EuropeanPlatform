import type { AddressInfo } from "node:net";

import { expect, request } from "@playwright/test";
import { test } from "@shared/e2e/fixtures/page-auth";
import {
  createTestContext,
  expectToastMessage,
  selectOption,
  typeOneTimeCode
} from "@shared/e2e/utils/test-assertions";
import { completeSignupFlow, getVerificationCode, testUser } from "@shared/e2e/utils/test-data";
import { step } from "@shared/e2e/utils/test-step-wrapper";
import { createHash } from "node:crypto";
import { createServer } from "node:http";

// A real, public client metadata document: the authorization server only fetches the documents of the providers in
// its catalog, so a document served by the test itself would be refused. The client is a developer tool that redirects
// to the user's own computer on any port, so the test listens on a free port and stands in for the client's callback.
const clientId = "https://claude.ai/oauth/claude-code-client-metadata";
const clientName = "Claude Code";
const clientCallbackServer = createServer((_, response) => response.end("Returned to the client"));
const codeVerifier = "end-to-end-test-code-verifier-with-at-least-43-characters";

function getCallbackOrigin() {
  return `http://localhost:${(clientCallbackServer.address() as AddressInfo).port}`;
}

function createAuthorizeUrl(state: string, authorizedClientId = clientId) {
  const codeChallenge = createHash("sha256").update(codeVerifier).digest("base64url");
  const parameters = new URLSearchParams({
    response_type: "code",
    client_id: authorizedClientId,
    redirect_uri: `${getCallbackOrigin()}/callback`,
    scope: "mcp",
    state,
    code_challenge: codeChallenge,
    code_challenge_method: "S256"
  });
  return `/oauth/authorize?${parameters.toString()}`;
}

test.beforeAll(async () => {
  await new Promise<void>((resolve) => clientCallbackServer.listen(0, "localhost", resolve));
});

test.afterAll(async () => {
  await new Promise((resolve) => clientCallbackServer.close(resolve));
});

test.describe("@smoke", () => {
  /**
   * Connects an AI client to an account through the OAuth authorization flow:
   * - A signed-out user is sent to login and returns to the same request
   * - A client the account does not allow cannot be allowed by the user
   * - The owner allows the client's provider in account settings
   * - The consent page names the client, where it redirects, and warns about a local client
   * - Declining returns to the client with access_denied and no code
   * - A user whose session ends on the consent page returns to the same request after logging in
   * - Allowing returns to the client with a code
   * - The client exchanges the code for a token and calls a tool on the MCP endpoint as the user
   * - The MCP endpoint refuses a request without a token and says where its metadata is
   * - The user sees the connected client in their settings and disconnects it
   * - The MCP endpoint refuses the disconnected client's token at once
   * - A developer tool the user already allowed is asked about again
   */
  test("should connect an AI client the owner allows through login and consent, handle decline, call the MCP endpoint, disconnect the client, and ask again next time", async ({
    page
  }) => {
    const context = createTestContext(page);
    const user = testUser();
    const callbackOrigin = getCallbackOrigin();
    let appOrigin = "";
    let accessToken = "";

    // A new user in every run: the user owns a new account, which allows no AI clients yet.
    await step("Sign up a new user and log out & verify the user exists")(async () => {
      await completeSignupFlow(page, expect, user, context, false);
    })();

    // === SIGN IN THROUGH THE FLOW ===
    await step("Open an authorization request while signed out & verify redirect to login")(async () => {
      await page.goto(createAuthorizeUrl("first-request"));

      await expect(page.getByRole("heading", { name: "Hi! Welcome back" })).toBeVisible();
      appOrigin = new URL(page.url()).origin;
    })();

    await step("Log in with email & verify the consent page says the account does not allow the client")(async () => {
      await page.getByRole("textbox", { name: "Email" }).fill(user.email);
      await page.getByRole("button", { name: "Log in with email" }).click();
      await expect(page).toHaveURL((url) => url.pathname === "/login/verify");
      await typeOneTimeCode(page, getVerificationCode());

      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      await expect(page.getByText(`This account does not allow ${clientName}`)).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeDisabled();
    })();

    // === THE OWNER ALLOWS THE CLIENT ===
    await step("Allow the client in account settings & verify the choice is saved")(async () => {
      await page.goto("/account/settings");
      await expect(page.getByText("No AI client can connect to your account yet.")).toBeVisible();
      await page.getByRole("switch", { name: clientName }).click();

      await expectToastMessage(context, "AI clients updated successfully");
      await expect(page.getByRole("switch", { name: clientName })).toBeChecked();
    })();

    await step("Open the request again & verify the consent page describes the client")(async () => {
      await page.goto(createAuthorizeUrl("first-request"));

      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeEnabled();
      await expect(page.getByText("localhost", { exact: true })).toBeVisible();
      await expect(page.getByText("This client runs on your own computer")).toBeVisible();
      await expect(page.getByText("Act on your behalf in this account, with the same access you have")).toBeVisible();
    })();

    // === DECLINE ===
    await step("Decline the request & verify return to the client with access denied")(async () => {
      await page.getByRole("button", { name: "Decline" }).click();

      await expect(page).toHaveURL((url) => url.origin === callbackOrigin && url.pathname === "/callback");
      const callbackUrl = new URL(page.url());
      expect(callbackUrl.searchParams.get("error")).toBe("access_denied");
      expect(callbackUrl.searchParams.get("state")).toBe("first-request");
      expect(callbackUrl.searchParams.has("code")).toBe(false);
    })();

    // === ALLOW ===
    await step("Open a new request while signed in & verify the consent page is shown again")(async () => {
      await page.goto(createAuthorizeUrl("second-request"));

      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
    })();

    await step("Lose the session on the consent page and log in again & verify return to the same request")(
      async () => {
        context.monitoring.expectedStatusCodes.push(401);
        await page.context().clearCookies();
        await page.reload();
        await expect(page.getByRole("heading", { name: "Hi! Welcome back" })).toBeVisible();
        await page.getByRole("textbox", { name: "Email" }).fill(user.email);
        await page.getByRole("button", { name: "Log in with email" }).click();
        await expect(page).toHaveURL((url) => url.pathname === "/login/verify");
        await typeOneTimeCode(page, getVerificationCode());

        await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      }
    )();

    await step("Allow access & verify return to the client with a code")(async () => {
      await page.getByRole("button", { name: "Allow access" }).click();

      await expect(page).toHaveURL((url) => url.origin === callbackOrigin && url.searchParams.has("code"));
      const callbackUrl = new URL(page.url());
      expect(callbackUrl.searchParams.get("state")).toBe("second-request");
      expect(callbackUrl.searchParams.get("iss")).toBeTruthy();
    })();

    // === CALL THE MCP ENDPOINT AS THE CLIENT ===
    await step("Call the MCP endpoint without a token & verify the challenge names the resource metadata")(async () => {
      const client = await request.newContext({ baseURL: appOrigin, ignoreHTTPSErrors: true });

      const response = await client.post("/mcp", { data: { jsonrpc: "2.0", id: 1, method: "tools/list" } });

      expect(response.status()).toBe(401);
      expect(response.headers()["www-authenticate"]).toContain(`${appOrigin}/.well-known/oauth-protected-resource/mcp`);
      const metadata = await (await client.get("/.well-known/oauth-protected-resource/mcp")).json();
      expect(metadata.resource).toBe(`${appOrigin}/mcp`);
      expect(metadata.authorization_servers).toEqual([`${appOrigin}/`]);
    })();

    await step("Exchange the code and call the test tool & verify it answers as the signed-in user")(async () => {
      const client = await request.newContext({ baseURL: appOrigin, ignoreHTTPSErrors: true });
      const tokenResponse = await client.post("/oauth/token", {
        form: {
          grant_type: "authorization_code",
          client_id: clientId,
          code: new URL(page.url()).searchParams.get("code") ?? "",
          redirect_uri: `${callbackOrigin}/callback`,
          code_verifier: codeVerifier
        }
      });
      const tokens = await tokenResponse.json();

      const toolResponse = await client.post("/mcp", {
        headers: { Authorization: `Bearer ${tokens.access_token}`, Accept: "application/json, text/event-stream" },
        data: { jsonrpc: "2.0", id: 1, method: "tools/call", params: { name: "who_am_i", arguments: {} } }
      });

      expect(tokenResponse.status()).toBe(200);
      expect(toolResponse.status()).toBe(200);
      expect(await toolResponse.text()).toContain(user.firstName);
      accessToken = tokens.access_token;
    })();

    // === DISCONNECT THE CLIENT ===
    await step("Open the connected AI clients page & verify the client is listed with where it returns to")(
      async () => {
        await page.goto("/user/ai-clients");

        await expect(page.getByRole("heading", { name: "Connected AI clients" })).toBeVisible();
        await expect(page.getByText(clientName, { exact: true })).toBeVisible();
        await expect(page.getByText("Verified", { exact: true })).toBeVisible();
        await expect(page.getByText("Acts on your behalf in this account")).toBeVisible();
      }
    )();

    await step("Disconnect the client and confirm & verify it is no longer listed")(async () => {
      await page.getByRole("button", { name: "Disconnect" }).click();
      await expect(page.getByRole("alertdialog", { name: `Disconnect ${clientName}?` })).toBeVisible();
      await page.getByRole("alertdialog").getByRole("button", { name: "Disconnect" }).click();

      await expectToastMessage(context, "AI client disconnected successfully");
      await expect(page.getByText("You have not connected any AI clients to this account.")).toBeVisible();
    })();

    await step("Call the MCP endpoint with the disconnected client's token & verify it is refused")(async () => {
      const client = await request.newContext({ baseURL: appOrigin, ignoreHTTPSErrors: true });

      const response = await client.post("/mcp", {
        headers: { Authorization: `Bearer ${accessToken}`, Accept: "application/json, text/event-stream" },
        data: { jsonrpc: "2.0", id: 1, method: "tools/list" }
      });

      expect(response.status()).toBe(401);
    })();

    // === ASKED AGAIN ===
    await step("Open another request for the allowed client & verify the consent page asks again")(async () => {
      await page.goto(createAuthorizeUrl("third-request"));

      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeEnabled();
    })();
  });
});

test.describe("@comprehensive", () => {
  /**
   * Connects an AI client for a user who belongs to two accounts:
   * - Only the user's first account allows the client
   * - The consent page selects the current account, which does not allow the client, and offers the one that does
   * - Choosing the other account switches to it and keeps the same request
   * - Allowing gives the client access to the chosen account
   * - A client without a metadata document registers itself and is shown as not verified
   * - The account does not allow such a client until the owner allows other AI clients
   * - A client that registered itself is asked about again the next time
   */
  test("should let a user in several accounts choose which account an AI client is connected to, and connect a client that registered itself", async ({
    page
  }) => {
    test.setTimeout(120000);
    const context = createTestContext(page);
    const user = testUser();
    const secondOwner = testUser();
    const timestamp = Date.now().toString().slice(-6);
    const primaryTenantName = `Primary-${timestamp}`;
    const secondaryTenantName = `Secondary-${timestamp}`;
    const callbackOrigin = getCallbackOrigin();
    const registeredClientName = `Registered-${timestamp}`;
    let registeredClientId = "";

    const renameAccount = async (name: string) => {
      await page.goto("/account/settings");
      await page.getByRole("textbox", { name: "Account name" }).clear();
      await page.getByRole("textbox", { name: "Account name" }).fill(name);
      await page.getByRole("button", { name: "Save changes" }).click();
      await expectToastMessage(context, "Account settings updated successfully");
    };

    const logOut = async () => {
      context.monitoring.expectedStatusCodes.push(401);
      await page.getByRole("button", { name: "User menu" }).dispatchEvent("click");
      await expect(page.getByRole("menu")).toBeVisible();
      await page.getByRole("menuitem", { name: "Log out" }).dispatchEvent("click");
      await expect(page.getByRole("heading", { name: "Hi! Welcome back" })).toBeVisible();
    };

    // === A USER IN TWO ACCOUNTS ===
    await step("Sign up the user with a first account that allows the client & verify the choice is saved")(
      async () => {
        await completeSignupFlow(page, expect, user, context);
        await renameAccount(primaryTenantName);
        await page.getByRole("switch", { name: clientName }).click();

        await expectToastMessage(context, "AI clients updated successfully");
        await logOut();
      }
    )();

    await step("Sign up a second owner and invite the user & verify the invitation is sent")(async () => {
      await completeSignupFlow(page, expect, secondOwner, context);
      await renameAccount(secondaryTenantName);
      await page.getByLabel("Main navigation").getByRole("link", { name: "Users" }).click();
      await page.getByRole("button", { name: "Invite user" }).click();
      await page.getByRole("textbox", { name: "Email" }).fill(user.email);
      await page.getByRole("button", { name: "Send invite" }).click();

      await expectToastMessage(context, "User invited successfully");
      await logOut();
    })();

    await step("Log in as the user and accept the invitation & verify the switch to the second account")(async () => {
      await page.getByRole("textbox", { name: "Email" }).fill(user.email);
      await page.getByRole("button", { name: "Log in with email" }).click();
      await expect(page.getByRole("heading", { name: "Enter your verification code" })).toBeVisible();
      await typeOneTimeCode(page, getVerificationCode());
      await page.waitForURL((url) => !url.pathname.startsWith("/login"));
      await page.goto("/dashboard");
      await page.getByRole("button", { name: "View invitation" }).click();
      await expect(page.getByRole("dialog", { name: "Accept invitation" })).toBeVisible();
      await page.getByRole("button", { name: "Accept invitation" }).click();

      await expect(page.getByRole("button", { name: "User menu" })).toContainText(secondaryTenantName);
    })();

    // === CHOOSE THE ACCOUNT ON THE CONSENT PAGE ===
    await step("Open an authorization request & verify the current account does not allow the client")(async () => {
      await page.goto(createAuthorizeUrl("choose-account"));

      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      await expect(page.getByRole("combobox", { name: "Account" })).toContainText(secondaryTenantName);
      await expect(page.getByText(`This account does not allow ${clientName}`)).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeDisabled();
    })();

    await step("Choose the first account & verify the same request continues in that account")(async () => {
      await selectOption(page.getByRole("combobox", { name: "Account" }), page, primaryTenantName);

      await expect(page.getByText(primaryTenantName, { exact: true })).toBeVisible();
      await expect(page.getByRole("heading", { name: `Connect ${clientName}?` })).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeEnabled();
    })();

    await step("Allow access & verify return to the client with a code")(async () => {
      await page.getByRole("button", { name: "Allow access" }).click();

      await expect(page).toHaveURL((url) => url.origin === callbackOrigin && url.searchParams.has("code"));
      expect(new URL(page.url()).searchParams.get("state")).toBe("choose-account");
    })();

    await step("Return to the app & verify the user is in the first account")(async () => {
      await page.goto("/dashboard");

      await expect(page.getByRole("button", { name: "User menu" })).toContainText(primaryTenantName);
    })();

    // === A CLIENT THAT REGISTERS ITSELF ===
    await step("Register a client and open its request & verify it is not verified and the account does not allow it")(
      async () => {
        const client = await request.newContext({ baseURL: new URL(page.url()).origin, ignoreHTTPSErrors: true });
        const registration = await client.post("/oauth/register", {
          data: { client_name: registeredClientName, redirect_uris: [`${callbackOrigin}/callback`] }
        });
        expect(registration.status()).toBe(201);
        registeredClientId = (await registration.json()).client_id;
        await page.goto(createAuthorizeUrl("registered-client", registeredClientId));

        await expect(page.getByRole("heading", { name: `Connect ${registeredClientName}?` })).toBeVisible();
        await expect(page.getByText("This client has not proven who it is")).toBeVisible();
        await expect(page.getByText(`This account does not allow ${registeredClientName}`)).toBeVisible();
        await expect(page.getByRole("button", { name: "Allow access" })).toBeDisabled();
      }
    )();

    await step("Allow other AI clients in account settings & verify the choice is saved")(async () => {
      await page.goto("/account/settings");
      await page.getByRole("switch", { name: "Other AI clients" }).click();

      await expectToastMessage(context, "AI clients updated successfully");
      await expect(page.getByRole("switch", { name: "Other AI clients" })).toBeChecked();
    })();

    await step("Open the registered client's request and allow access & verify return to the client with a code")(
      async () => {
        await page.goto(createAuthorizeUrl("registered-client", registeredClientId));
        await expect(page.getByText("This client has not proven who it is")).toBeVisible();
        await page.getByRole("button", { name: "Allow access" }).click();

        await expect(page).toHaveURL((url) => url.origin === callbackOrigin && url.searchParams.has("code"));
        expect(new URL(page.url()).searchParams.get("state")).toBe("registered-client");
      }
    )();

    await step("Open the registered client's request again & verify the user is asked again")(async () => {
      await page.goto(createAuthorizeUrl("registered-again", registeredClientId));

      await expect(page.getByRole("heading", { name: `Connect ${registeredClientName}?` })).toBeVisible();
      await expect(page.getByRole("button", { name: "Allow access" })).toBeEnabled();
    })();
  });
});
