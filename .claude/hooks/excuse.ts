// The banned excuse phrase, with or without its hyphen and in any case, and the reminder both excuse hooks give
export const excusePattern = /pre-?existing/i;

export const excuseReminder = `REMINDER: that phrase is not an accepted excuse.

Main is always clean -- CI enforces this. Any failure on the branch was introduced by us and must be fixed before any approval, handoff, or commit. The Boy Scout Rule applies: leave the code in a better state than you found it.

Pull the andon cord: stop and fix the failure. If it is outside your scope and you are in multi-agent mode, escalate to the team lead. Never approve, hand off, or commit with known failures.`;
