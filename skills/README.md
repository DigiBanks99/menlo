# Menlo budget skills

Skills that teach Claude how to model the household's budget through Menlo's connector. Each skill is a folder with a `SKILL.md`. They are separate from the skills in `.claude/skills`, which are for building Menlo.

## The eval host

The skills' evals run against the eval host: Menlo on an empty, migrated PostgreSQL database in a container, with the connector signed in through a test token issuer, so Claude Code can connect without a Microsoft sign-in. It only runs in the Development environment and refuses to start in any other.

It needs a Docker-compatible engine. On a machine with none, set `MENLO_EVAL_POSTGRES` to the connection string of an empty database instead.

Stop the AppHost first if it is running, then start the host from the repository root:

```shell
dotnet run --project src/api/Menlo.EvalHost
```

The `eval-host` launch profile sets `ASPNETCORE_ENVIRONMENT=Development`. Add `-- <port>` to change the port (default 5280). The host prints the connector's URL and a bearer token that is valid for 12 hours, and signs the token in as a member named "Eval Member". Press Ctrl+C to stop it and delete the database.

## Pointing Claude Code at it

Run the command the host prints:

```shell
claude mcp add --transport http menlo-eval http://localhost:5280/mcp --header "Authorization: Bearer <token>"
```

For a run in a script, or one that must not wait for an approval, put the same into a file and pass it:

```json
{
  "mcpServers": {
    "menlo-eval": {
      "type": "http",
      "url": "http://localhost:5280/mcp",
      "headers": { "Authorization": "Bearer <token>" }
    }
  }
}
```

```shell
claude -p --strict-mcp-config --mcp-config menlo-eval.json "Call who_am_i"
```

Do not commit that file: it holds a token. Its tools appear as `mcp__menlo-eval__<tool>`.

## The skills

Nine recipe skills, one folder each: `menlo-categories-and-lines`, `menlo-who-pays`, `menlo-beneficiary`, `menlo-event-line`, `menlo-yearly-change`, `menlo-seasonal-variation`, `menlo-payslip`, `menlo-rental-unit` and `menlo-trigger`. Each stands alone and may name the others. A recipe says what each kind of workbook row becomes, which tools to call in which order, and what to check afterwards.

## Running the evals

Each skill has its scenarios in `<skill>/evals/<case>/`, in skill-creator's case layout: `prompt.md` (the task; `{{year}}` is replaced with a fresh budget year, so cases don't touch each other), `case.yaml` (the outcome) and `graders/` (one assertion per file). Evals run locally, on demand, and not in CI.

With the eval host running (see above), run them from the repository root:

```shell
export MENLO_EVAL_TOKEN=<the bearer token the host printed>
python3 skills/run-evals.py                                   # every skill
python3 skills/run-evals.py menlo-trigger                      # one skill
python3 skills/run-evals.py menlo-trigger --case trigger-moves # one case
python3 skills/run-evals.py --no-skill                         # the same cases without the skill, to see what it adds
```

Pass `--host-log <file>` instead of the variable when the host's output is in a file. The script needs `python3` and the `claude` CLI, and uses `--model sonnet` unless told otherwise.

For each case it runs `claude -p` headlessly with the host's connector (`--strict-mcp-config`, only `mcp__menlo-eval__*` tools allowed) and the skill's `SKILL.md` and `references/` appended to the system prompt. It then reads the budget back from the host and has Claude grade each assertion in `graders/` against the tool calls and the saved budget. It prints one PASS or FAIL line per case, with the failed assertions and the evidence, and writes the transcript, the budget and `grading.json` to `skills/eval-results/` (not committed). The exit code is non-zero when a case fails.

The host has two members, Eval Member (whom the token signs in as) and Eval Partner, so scenarios can split who pays. Years are chosen at random from 3000 to 9000, which is always open. Restart the host to empty the database.
