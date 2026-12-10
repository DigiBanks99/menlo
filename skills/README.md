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
