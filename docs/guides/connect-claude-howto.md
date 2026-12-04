# Connect Claude to Menlo

How the owner sets up Entra ID and claude.ai so a member can use Menlo through Claude. The endpoint is described in the [MCP API](../reference/mcp-api.md).

## In Entra ID

### 1. Expose a scope on Menlo's app registration

On the existing Menlo app registration:

1. **Expose an API**: set the Application ID URI to `api://<menlo-client-id>` if it isn't set.
2. **Add a scope** named `mcp.access`. Who can consent: **Admins and users**. Display name "Use Menlo through Claude", state **Enabled**.
3. **Manifest**: set `api.requestedAccessTokenVersion` to `2`. Menlo expects v2 tokens, whose audience is the client ID and whose issuer is `https://login.microsoftonline.com/<tenant>/v2.0`.

### 2. Register "Menlo for Claude"

1. **New registration**, single tenant. Platform **Web**, redirect URI `https://claude.ai/api/mcp/auth_callback` (the callback in [Anthropic's connector guidance](https://support.claude.com/en/articles/11175166-custom-connectors)).
2. **API permissions**: add delegated `mcp.access` from Menlo's API, plus `openid`, `profile` and `offline_access` from Microsoft Graph, then **Grant admin consent**.
3. **Certificates & secrets**: create a client secret and copy its value.

### 3. Menlo

Set the repository variable `FEATURES_MCP` to `true` and deploy. `Mcp__Audience` defaults to the existing client ID and `Mcp__Scope` to `mcp.access`.

Anything in front of Menlo, such as Cloudflare Access or a WAF rule, must let `/mcp` and `/.well-known/oauth-protected-resource` through.

## In claude.ai

1. Sign in to Menlo in the browser once, so the member has a `User`.
2. **Settings → Connectors → Add custom connector**: the URL is `https://<menlo host>/mcp`.
3. **Advanced settings**: the client ID and secret of "Menlo for Claude".
4. **Connect**, sign in with Microsoft and consent. Ask Claude "who am I in Menlo?": it calls `who_am_i` and answers with the member's name.
