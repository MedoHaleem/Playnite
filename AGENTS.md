# AGENTS.md

Guidance for AI agents working in this repo.

## Installed distribution

The source tree is not the Playnite the user runs. Read `docs/agents/installed-distribution.md` and `AGENTS.local.md` before deploying or copying a build onto that install, before launching that install, and before changing add-on browser access.

## Agent skills

### Issue tracker

Issues are tracked as local markdown files under `.scratch/<feature-slug>/`. No external PR triage surface. See `docs/agents/issue-tracker.md`.

### Triage labels

Uses the five default canonical role strings (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`), recorded as a `Status:` line in each local issue file. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context layout: one `CONTEXT.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
