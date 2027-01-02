---
paths: **/*.cs
description: Rules for comments and XML documentation comments in C# code: what a comment may say, its shape, its length, and what the build checks
---

# Code Comments

Guidelines for comments and XML documentation comments in C# code. The build checks the shape; the content is checked in review.

## Implementation

1. Explain in code first. A comment is for what the code cannot say: the intent, a reason that is not obvious, or a consequence to warn about
2. Write what the declaration does and what its signature does not already say. A comment never:
   - Restates the name or the type
   - Narrates how the code changed, what a fix was, or which ticket asked for it; that belongs in the commit message
   - Names its callers, describes alternatives that were rejected, or instructs the next author
   - Holds code that is commented out, or marks a closing brace
3. Check every claim in a comment you write or touch (a format, a default, a behaviour) against the code
4. Use a `///` documentation comment above a type or a member, and `//` only inside a body. A `//` comment above a declaration fails the build (`RCS1181`)
   - Write `/// <summary>text</summary>` on one line when it fits; otherwise put the text on lines of its own, indented four spaces inside the tag
   - Use `<inheritdoc />` on a member that implements a documented interface member
5. Keep a `<summary>` to three sentences. Background a reader needs beyond that goes in `<remarks>`, with each paragraph in a `<para>` when there are several; a blank line inside a tag fails the build (`RCS1226`)
6. Document all parameters or none. A method or a positional record with a `<param>` tag for some parameters but not all fails the build (`CS1573`)
   - Each tag states a fact the name and the type do not
   - A `<returns>` tag is optional
7. Do not add a summary to every public member. One is required only where another rule asks for it, such as a repository method that disables a query filter (see [Repositories](/.claude/rules/backend/repositories.md)) and every public member of `Scaleway.Sdk` (see [Scaleway SDK](/.claude/rules/backend/scaleway-sdk.md))
8. In tests, use only the `// Arrange`, `// Act` and `// Assert` section comments described in [API Tests](/.claude/rules/backend/api-tests.md), plus a comment for a reason the test name cannot carry

## Examples

### Example 1 - Content

```csharp
// ✅ DO: State a fact the signature does not
/// <summary>.git is a directory in the root checkout and a file in git worktrees.</summary>
private static bool IsWorktree(string repositoryRoot)

// ✅ DO: Say what it does first, then why
/// <summary>
///     Pins maxUnavailable: 0 on every Deployment; maxSurge stays 1. The publisher emits maxUnavailable: 1, and
///     with a single replica the last ready pod then terminates before its replacement passes readiness, which the
///     edge answers with 504.
/// </summary>
private async Task PatchRolloutStrategyAsync(string templatesFolder)

// ❌ DON'T: Restate the name
// Get available self-contained systems
private static readonly string[] AvailableSelfContainedSystems = SelfContainedSystemHelper.GetAvailableSelfContainedSystems();

// ❌ DON'T: Narrate the change
// Regression: snapshot used to be built from the just-mutated subscription, making mismatch unreachable.
```

### Example 2 - Shape

```csharp
// ✅ DO: A documentation comment above a member, and the background in remarks
/// <summary>
///     Authorization policy used by all read endpoints under `/api/back-office/*`. Deliberately permissive: any
///     authenticated back-office identity passes — no group claim is required.
/// </summary>
/// <remarks>
///     This is by design — all EuropeanPlatform employees have read access to back-office data, and no back-office
///     data is restricted to a subset of staff. The read/write split is intentional.
/// </remarks>
public const string PolicyName = "BackOfficePolicy";

// ❌ DON'T: A `//` comment above a member, or a comment at the end of its line
private const string CorrectOneTimePassword = "UNLOCK"; // UNLOCK is a special global OTP for development and tests
```

### Example 3 - Parameters

```csharp
// ✅ DO: Document every parameter, each with a fact of its own
/// <param name="Id">The id of the stage, which a finding prints.</param>
/// <param name="Mode">Scaleway's WAF mode: "enable" (blocking), "log_only" or "disable".</param>
/// <param name="ExclusionRuleCount">How many exclusion rules the stage has; zero when the API returns none.</param>
public sealed record WafStageSnapshot(string Id, string Mode, int ExclusionRuleCount);

// ❌ DON'T: Document some parameters and not the rest
/// <param name="Mode">Scaleway's WAF mode: "enable" (blocking), "log_only" or "disable".</param>
public sealed record WafStageSnapshot(string Id, string Mode, int ExclusionRuleCount);
```
