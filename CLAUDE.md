# Menlo - CLAUDE.md

@AGENTS.md

## Hard rules

One plain sentence per rule. Auto mode reads this file, so keep a rule's sentence here even when a permission rule, hook, test or CI check enforces it.

### Git and GitHub

- Never commit on `main`.
- Never force-push or delete `main`.
- Never merge a pull request; the owner merges, by rebase.
- Never create merge commits; rebase instead.
- Force-push only with `--force-with-lease`, and only to a pull request branch an agent created.
- Never discard work with `git checkout` or `git switch`.
- Name branches `<type>/<issue>-<slug>`.
- Use conventional commits, with a body that references the GitHub issue.
- Never edit a closed issue.
- Close an issue only through `Closes #<n>` in a pull request, unless it has a `wayfinder:` label.

### Secrets and tools

- Never read, print, commit, upload or paste `.auth.json`.
- Never commit `.act.secrets`.
- Never install a .NET SDK with winget; ask the owner, who uses `dotnetup`.
- Update Aspire only with `aspire update`.
- Stop the AppHost before `dotnet build` or `dotnet test`.

### Code and docs

- Never add a `docs/requirements/` folder.
- Format .NET code with `dotnet format` before committing.
- Keep changed C# files under `src/api/Menlo.Api` at 70% line coverage or more.
- Read the time from `TimeProvider`, never from `DateTime.Now` and its relatives.
- Never use an inline style, an inline event handler or `@inject` in a `.razor` file, or a `<script>` in a page.
- Never write a hex colour outside the design tokens.
- Never reference the rest of Menlo from `Menlo.Ui`.
- Mark every service parameter of an endpoint `[FromServices]`.
- Never wait for `LoadState.NetworkIdle` in a browser test.
- Never inject `MenloDbContext` into a feature handler; inject its slice interface.
- Never use in-memory EF Core in a test.
