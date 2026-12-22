# Hooks

Which hook does what for each agent, and for git. Claude Code and Copilot read different config formats, so each has its own config file, but every config calls the same scripts and holds no logic of its own (decision on #485).

| What | Script | Git | Claude Code | Copilot (VS Code) |
| --- | --- | --- | --- | --- |
| Format staged files before a commit | [`.githooks/pre-commit`](../../.githooks/pre-commit) | `pre-commit` hook | runs through git | runs through git |
| Block commits on `main` and `git checkout`/`git switch` forms that discard work | [`git-guard.cs`](git-guard.cs) | n/a | `PreToolUse` in [`.claude/settings.json`](../../.claude/settings.json) (Bash and PowerShell; a shell pre-filter skips payloads without `git`) | `PreToolUse` in [`git-guard.json`](git-guard.json) |
| Start Docker, trust the dev certificate and set .NET/Aspire variables in cloud sessions | [`session-start.sh`](session-start.sh) | n/a | `SessionStart` in [`.claude/settings.json`](../../.claude/settings.json) | n/a |

`.claude/settings.json` also holds the permission allowlist for `dotnet`, `aspire`, `gh`, read-only git and branch navigation. Its `ask` list keeps a prompt on destructive `gh` commands: issue delete and transfer, repo and release deletes, secrets, variables, rulesets, and `gh api` DELETE/PUT, in both Bash and PowerShell. Its `deny` list blocks `gh pr merge` (the owner merges), reading `.auth.json`, and writing under `docs/requirements/`. Deny rules apply to every session and skill, and [`CLAUDE.md`](../../CLAUDE.md) states each one in a plain sentence.

## Format on commit

Enable it once per clone with `git config core.hooksPath .githooks`. If you already have a `core.hooksPath`, call `.githooks/pre-commit` from your own hook instead.

The hook formats the staged `.cs`/`.csproj` files with `dotnet format`, then re-stages them. If a file is only partly staged, the hook stops: re-staging it would pull in the unstaged hunks. Skip the hook once with `git commit --no-verify`. CI checks the formatting of the whole solution, so unformatted code still fails there.

## Git guard

`git-guard.cs` is a .NET file-based app, run with `dotnet run --file`. The first run builds it, which takes about 20 s. After that it is cached and takes about 0.5 s. It reads the hook payload on stdin and checks `tool_input.command`:

- `commit`, `cherry-pick`, `revert` and `am` are blocked while the branch is `main` (or `master`). Switching to `main` is fine. `git switch -c x && git commit` is judged on `x`.
- `git checkout` is allowed only for branch navigation: `<branch>`, `-b <new> [<start>]`, `-`, `--detach`. Paths, `--`, `-f`, `--ours/--theirs`, `-p`, `-m` and `-B` are blocked.
- `git switch` is blocked with `--discard-changes`, `-f`, `-m` or `-C`.
- It looks through `env`, `sudo`, `time`, `xargs` and similar wrappers, and into `sh -c`, `bash -c`, `pwsh -Command` and `cmd /c` strings. It sees the command text only, so `$VAR` and `$(...)` are not expanded.

A block exits 2 with the reason on stderr; both agents show that to the model. Anything else exits 0 with no output. In Claude Code the hook command fails closed: if the guard can't run at all (dotnet missing, or a build error or lock), it exits 2 and git commands are blocked until it runs again. The Copilot entry has no tool filter, so the guard starts for every Copilot tool call. That costs about 0.5 s, the same order as the old format hook.

The code avoids reflection-based serialization, so it stays AOT-safe. To use a native binary, `dotnet publish .github/hooks/git-guard.cs` (this needs the platform C++ linker) and point both configs at the output.

Test it with `bash .github/hooks/tests/git-guard.tests.sh`. CI runs the same tests on Linux when the hooks change; the cases with Windows paths run only on Windows.

## Cloud session start

`session-start.sh` runs at the start (and resume) of every Claude Code session, but does nothing unless `CLAUDE_CODE_REMOTE` is `true`, so local sessions are untouched. In a cloud session it:

- writes `DOTNET_ROOT`, `DOTNET_CLI_TELEMETRY_OPTOUT`, `ASPIRE_BIN` and the dotnetup, .NET SDK and Aspire `PATH` entries to `$CLAUDE_ENV_FILE`, because the agent's shells don't read `~/.bashrc`;
- runs `dotnet dev-certs https --trust` and adds `~/.aspnet/dev-certs/trust` to `SSL_CERT_DIR`, which OpenSSL clients need to trust the certificate;
- starts `dockerd` if it isn't running (log in `/tmp/dockerd.log`), so Testcontainers can start PostgreSQL, and prints one line saying whether Docker is running, which the session reads as context. It starts the daemon with `nohup`, so `service docker status` says "not running" even when it is; check with `docker ps`.

The environment's setup script installs the tools; this hook can't live there, because the setup script runs only when a fresh container is built and shouldn't leave a daemon running. A failed step is reported on stderr and skipped, and the script always exits 0.

## Revisit

Keeping both configs makes switching agents easy, at the cost of upkeep. Merge them if Claude Code adopts a shared hook format, or drop `git-guard.json` if Copilot is no longer used.
