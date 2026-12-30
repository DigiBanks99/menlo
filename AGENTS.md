# Menlo - AGENTS.md

Menlo is an AI-enhanced household management application, built for one South African household. What it does, its features and capabilities, and the principles every Requirement is shaped by are in [`docs/explanations/product-vision.md`](docs/explanations/product-vision.md).

## Working with the owner

- When a request or an answer can be read more than one way, ask before acting. Don't pick a reading and proceed, and don't create or change issues, branches or PRs on a guess.
- Ask one question at a time. Put the most important one first and hold the rest until it is answered.
- When the owner answers a question you asked, such as "do it now", it answers that question. Act on that choice and nothing else, and don't swap in a different option you prefer.

## Where Things Live

- **Backend**: `src/api/` (Menlo.Api, Menlo.AppHost) and `src/lib/` (Menlo.Lib, Menlo.AI)
- **UI**: `src/ui/Menlo.Ui` (the design system) and `src/api/Menlo.Api/Ui` (pages, by feature). See `docs/explanations/ui-architecture.md`
- **Requirements and specs**: GitHub issues on the [Menlo Roadmap](https://github.com/users/DigiBanks99/projects/2) project (see `docs/reference/work-items.md`). `docs/` is as-built. Don't add a `docs/requirements/` folder: its spec modules were distilled into `docs/` and deleted.
- **Repo skills**: `.claude/skills/` (`.agents/skills` links to it; see its README for Windows setup). Use `menlo-ui-pages` for any page, fragment or form, and `menlo-ui-components` for anything in `Menlo.Ui`
- **Hooks and permissions**: `.github/hooks/README.md`
- **Testing guide**: `docs/guides/testing-howto.md`
- **Global variables** (rates and other figures any feature can use): `docs/guides/global-variables-howto.md`
- **Repo**: <https://github.com/DigiBanks99/menlo>

## Documentation

`docs/`, `README.md`, `GLOSSARY.md`, this file and the repo skills describe only what the code does today.

- Don't write about planned, upcoming or future features, roadmaps, phases or "not yet" behaviour. That belongs in Requirement and Spec issues.
- Don't list what is out of scope or not supported. If it isn't built, leave it out.
- Don't track current state against future state: no status markers, "currently", "for now", TODOs or "will be" wording.
- When a change to the domain ships, update the domain docs to match and remove the old text. History lives in git and ADRs.

## Tech Stack

- .NET 11 with C# `LangVersion=preview` (set in `Directory.Build.props`), Entity Framework Core, PostgreSQL
- A server-rendered UI: static Razor components and htmx, plain CSS, Catppuccin Latte and Mocha. No Node toolchain (see ADR-007)
- Aspire for the local dev loop
- Deployed via GitHub Actions to an Oracle Cloud free-tier Arm VM behind Cloudflare tunnels (see ADR-004 and ADR-010)

## Running

Use `aspire` to run the application.

## Testing

- Use `aspire` and `playwright-cli` for interactive feature testing and validation
- Use `dotnet test` for every test (TUnit): domain, API, UI components, pages and browser tests
- The component gallery at `<app URL>/design` shows every UI component; it needs no sign-in in Development

### Signed-in testing

Agents can't do the Microsoft sign-in, so they reuse a session the owner saved:

- The session lives in `.auth.json` at the repo root. It holds session cookies: it's gitignored, so never commit, upload, paste or print it.
- Cookies belong to a hostname, so use one app URL throughout: the API URL from `aspire describe`, e.g. `https://localhost:7298`. `localhost` and `api-menlo.dev.localhost` don't share cookies.
- **Owner, once:** with Aspire running, `playwright-cli open --headed <app URL>/auth/login`, sign in, then `playwright-cli state-save .auth.json`.
- **Agent:** `playwright-cli state-load .auth.json`, `playwright-cli open <app URL>`, then check the session with `playwright-cli eval "async () => (await fetch('/auth/user', { headers: { Accept: 'application/json' } })).status"`. A 200 means signed in.
- If `.auth.json` is missing, the check returns 401, or the app redirects to `/sign-in` or Microsoft, stop and ask the owner to sign in again. Never type credentials or drive the Microsoft login.

## Linting and formatting

- `dotnet format`
- A git `pre-commit` hook formats staged .NET files. Enable it once per clone with `git config core.hooksPath .githooks`. CI fails when `dotnet format --verify-no-changes` finds unformatted code.

## API Coverage

**Guardrail:** Changed C# files under `src/api/Menlo.Api/**` must stay at or above **70% line coverage** in CI. The guardrail is enforced by `scripts/check-api-coverage-baseline.ps1`, which CI runs.

## Work items

Configuration for the global `to-requirement`, `to-specs` and `work-on-spec` skills. The model and Definitions of Ready and Done are in `docs/reference/work-items.md`.

Ready signal: Status "Ready" on the Menlo Roadmap project (`DigiBanks99`, project 2) and the `ready-for-agent` label. Find the open, non-Requirement issues that have both with:

```shell
gh issue list --state open --label ready-for-agent -L 200 --json number,labels,projectItems --jq '.[] | select(all(.labels[]; .name != "requirement") and any(.projectItems[]; .title == "Menlo Roadmap" and .status.name == "Ready")) | .number'
```

- Write Requirements and Specs with the sections of `.github/ISSUE_TEMPLATE/requirement.yml` and `spec.yml`, not the skills' own templates. Apply the `requirement`, `spec` or `task` label and make sure the issue is on the project (see "Agents and issues" in `docs/reference/work-items.md`). Link sub-issues and blockers with the native APIs.
- A Spec's acceptance criteria are the Requirement criteria named in its Slice, plus its Test cases.
- Work outside a Requirement is a bug (`bug`, which includes wrong docs) or tech debt (`tech-debt`), opened with its issue form. An agent may mark one Ready, with Status and `ready-for-agent`, only when it meets the "Ready: bugs and tech debt" checklist in `docs/reference/work-items.md`. If anything is ambiguous, move it to Refining instead.
- Branches are `<type>/<issue>-<slug>`.
- Comment progress on the issue being worked. While shaping (planning, triage, wayfinding, refinement: the Requirement is open and neither it nor any of its Specs is In progress or Done), agents may edit Requirement and Spec bodies, with a comment saying what changed and why. Once building starts, edit Spec or Task sections only when a PR changes the plan, comment what changed, why, and the PR, and suggest Requirement changes in a comment instead. Never edit a closed issue. See "Agents and issues" in `docs/reference/work-items.md`.

## Learnings

- You must not be on `main`. You may commit to an existing branch.
- Use conventional commits and reference the GitHub issue in the commit body.
- This section holds only engineering notes about operating the repo: build, test, CI, deploy and tooling. Put component, UI or domain notes in the relevant skill or doc. Keep each entry to one line.

<!-- Agent updates this section with discoveries - keep brief and engineering-focused -->

- Local GitHub Actions reproduction has a baseline helper at `scripts/act-ci.ps1`, using `ghcr.io/catthehacker/ubuntu:act-latest` for `pull_request` runs.
- Branch protection lives in `.github/rulesets/protected-branches.json` and requires the `Quality Gate` job by name; renaming that job or removing its `if: always()` blocks every merge.
- CI builds and pushes the arm64 image (`menlo-api:sha-<sha>`); CD deploys only by SHA, and only after CI succeeds on `main`. Jobs downstream of a skippable job need explicit `needs.<job>.result` checks.
- The production deploy job runs on the self-hosted Linux runner labelled `menlo-deploy`, only for `main` on `DigiBanks99/menlo`. Add that label to any replacement runner and keep its steps `shell: bash` (no pwsh on the host, see ADR-004).
- CD writes the real prod compose inline in `.github/workflows/cd.yml`; `deployment/docker-compose.prod.yml` is only a reference, so deploy config changes must go in both. A missing `ForwardedHeaders__KnownNetworks` there makes sign-in fail with AADSTS500112 (http reply address).
- Prod runs no model server: the API container uses host networking (listens on `127.0.0.1:8080`, Postgres at `127.0.0.1:5432`) and calls the VM's shared `llama-server` at `127.0.0.1:9931/v1`; forwarded headers are trusted from `127.0.0.0/8`.
- Prod is one host: the API image renders and serves the UI at `vars.FRONTEND_URL`. CD's post-deploy gate is `deployment/smoke-check.sh <url>`; run it locally to check prod.
- To test the production image locally, run the AppHost with `Menlo__BundledUi=true` (runs the root Dockerfile's image as `api-bundled` on http://localhost:8080), then `bash deployment/smoke-check.sh http://localhost:8080`.
- Update Aspire only with `aspire update`: it bumps the `Aspire.*` packages in `Directory.Packages.props` together. Dependabot ignores `Aspire.*` so they move in step. For build locks, follow the global `aspire-orchestration` skill and stop the AppHost first.
- Dependabot checks NuGet, the .NET SDK (`global.json`) and the .NET images (`Dockerfile`, pinned by digest) on Wednesday mornings, after Patch Tuesday. `cooldown: default-days: 3` keeps fresh releases out, except the .NET SDK, images and servicing packages. Auto-merge uses `--auto`, so it still waits for the required `Quality Gate`.
- `.github/hooks/git-guard.cs` blocks commits on `main` and `git checkout` forms that discard work. After changing it, run `bash .github/hooks/tests/git-guard.tests.sh`; CI runs it too, on Linux.
- `dotnet test` runs TUnit on Microsoft.Testing.Platform (`global.json` `test.runner`), not VSTest. Coverage is `--coverage --coverage-output-format cobertura`, TRX is `--report-trx`, filters are `--treenode-filter`, and a run that finds zero tests exits 8.
- CI's docs link check (`markdown-link-check`) scans the whole of every modified `.md` file, so a pre-existing broken link fails a docs PR. Run `npx markdown-link-check -c .config/markdown-link-check.json <file>` on changed files first.
- The UI's Content Security Policy is `script-src 'self'; style-src 'self'` in every environment (only `/scalar` and `/openapi` are relaxed, in Development). An inline `style`, `<script>` or `hx-on` is blocked and shows as a console error.
- htmx attribute inheritance is off (`disableInheritance`): put every `hx-*` attribute on the element that uses it. Only `hx-boost` on `<body>` inherits.
- Browser tests wait for htmx with `app.HtmxIdleAsync()`, never `LoadState.NetworkIdle` (it only covers page loads). htmx `defaultSettleDelay` is 0, so swapped-in content is live at once.
- The scoped CSS bundle is `Menlo.Api.styles.css`; asset URLs carry a build-version suffix, so a stale stylesheet after a rebuild means the app wasn't restarted.
- Stop the AppHost (`aspire stop`) before `dotnet build` or `dotnet test`: the running API locks `Menlo.Api.exe` and `Menlo.Ui.dll`.
- Browser tests (`[Category("E2E")]` in `Menlo.Api.Tests`) drive the installed Chrome; set `MENLO_E2E_BROWSER_CHANNEL` for another browser and `MENLO_E2E_HEADED=1` to watch.
- Cloud sessions start Docker from the `SessionStart` hook with `nohup dockerd`, so `service docker status` says "not running" even when it is; check with `docker ps` and leave `MENLO_TEST_POSTGRES` unset.
- Database and browser tests start PostgreSQL with Testcontainers, which needs a Docker-compatible engine pipe. Where there is none, browser tests (`PostgresApiFixture`) can use `MENLO_TEST_POSTGRES`, a connection string for an empty database.
- `BannedSymbols.txt` (BannedApiAnalyzers, in every project) bans `DateTime.Now`/`UtcNow`/`Today` and `DateTimeOffset.Now`/`UtcNow`, and `RS0030` is an error: read `TimeProvider` and test with `FakeTimeProvider`.
- `CS8509` (a `switch` expression that misses a value) is an error in every project. Leave out the `_` arm of a `switch` over a union, and a new case fails the build everywhere it is missing. An enum can hold a number without a name (`CS8524`), so prefer the union, or give the enum's `switch` a `_` arm that throws. Don't suppress either warning.
- `CA1848` is an error in every project: log with `logger.SomeXLogMessage(withParameter)`, a `[LoggerMessage]` extension method in an `internal static partial class <Thing>Log` in the file that uses it, never `logger.LogWarning(...)` and its relatives.
- `Menlo.Api` builds its minimal API endpoints at compile time (`EnableRequestDelegateGenerator`), so each test host starts in tens of milliseconds, not a second. Mark service parameters `[FromServices]`: the generator reads an unmarked one as a possible JSON body.
- Set `MENLO_TEST_TRACE=<file>` to write every span of a test run (TUnit, test host, ASP.NET Core, Npgsql) as JSON Lines; see `docs/guides/testing-howto.md`.
- Vendored front-end files (htmx, fonts) live in `src/ui/Menlo.Ui/wwwroot`; versions and sources are in `wwwroot/vendor/README.md`. Dependabot doesn't see them.
