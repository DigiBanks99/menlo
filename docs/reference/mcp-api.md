# MCP API Reference

Menlo serves an MCP endpoint that a member adds to claude.ai as a custom connector. See [ADR-009](../decisions/adr-009-mcp-connector.md) for why, and [Connect Claude to Menlo](../guides/connect-claude-howto.md) for the set-up.

The code is in `src/api/Menlo.Api/Mcp`.

## Feature flag

`Features:Mcp` is `true` in Development and `false` in CD (`FEATURES_MCP`). While it is off, the endpoints are not mapped: `/mcp` and `/.well-known/oauth-protected-resource` return `404`, and no MCP settings are needed.

## Configuration

| Setting | Meaning | Default |
| --- | --- | --- |
| `Mcp__Audience` | The client ID of Menlo's app registration, the audience of a token | `AzureAd__ClientId` |
| `Mcp__Scope` | The delegated scope a token needs in `scp` | `mcp.access` |
| `AzureAd__TenantId` | The tenant a token must come from | |

## Endpoints

### `POST /mcp`

MCP over Streamable HTTP, stateless. It needs the `McpAccess` policy: a bearer token from the configured tenant (`tid`), with the audience above and the scope in `scp`.

| Case | Answer |
| --- | --- |
| No token, or a bad one | `401`, `WWW-Authenticate: Bearer resource_metadata="<origin>/.well-known/oauth-protected-resource"` |
| Wrong tenant, or no scope (an app-only token has `roles` and no `scp`) | `403` |
| Valid token whose `oid` matches no `User` | `403` problem details, code `Auth.McpUserNotFound`: "Sign in to Menlo in the browser first." No `User` is created. |

The `McpAccess` policy authenticates with `McpBearer` only, so a session cookie never reaches `/mcp`, and a bearer token on `/api` is ignored.

### `GET /.well-known/oauth-protected-resource`

Anonymous. RFC 9728 metadata:

```json
{
  "resource": "https://<origin>/mcp",
  "authorization_servers": ["https://login.microsoftonline.com/<tenant>/v2.0"],
  "scopes_supported": ["api://<menlo-app-id>/mcp.access"],
  "bearer_methods_supported": ["header"]
}
```

## Tools

| Tool | Input | Result |
| --- | --- | --- |
| `who_am_i` | none | `{ userId, displayName, email }` of the matched `User` |

A failed tool call is an MCP result with `isError: true`, so Claude can read it. Transport and sign-in failures stay HTTP statuses.
