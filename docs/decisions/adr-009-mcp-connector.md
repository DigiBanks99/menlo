# ADR-009: Claude Connects Through an MCP Endpoint, With Entra ID as the Authorization Server

## Status

**Accepted** - 2026-12-04

## Context

Claude needs to act on Menlo as a member, through a custom connector in claude.ai. A connector speaks MCP over HTTP and signs the member in with OAuth. Menlo's browser sign-in is a cookie session (see [Authentication API](../reference/authentication-api.md)), which a connector cannot use.

The decision was taken while shaping [Import a budget through Claude](https://github.com/DigiBanks99/menlo/issues/797), and built in [The Claude connector signs in](https://github.com/DigiBanks99/menlo/issues/798).

## Decision

- **Menlo serves an MCP endpoint at `/mcp`**, Streamable HTTP through `ModelContextProtocol.AspNetCore`, in stateless mode: there is one API instance, and every tool is one request and one response.
- **A second authentication scheme, `McpBearer`, guards only `/mcp`.** It validates a JWT from Menlo's Entra tenant, with Menlo's API as audience and `mcp.access` in `scp`. The cookie scheme stays the default, and pages and `/api` never accept a bearer token.
- **Entra ID is the authorization server.** Menlo publishes RFC 9728 protected-resource metadata that names the tenant, and claude.ai signs the member in with Entra directly, using a pre-registered confidential client.
- **The member is found by the token's `oid`.** A token whose `oid` matches no `User` is refused; the connector never creates a `User`.
- **The endpoint is mapped only while `Features:Mcp` is on.**

## Options Considered

### 1. Entra ID as the authorization server (Selected)

- **Pros**: Menlo issues and stores no tokens or client registrations; sign-in, consent and revocation stay in Entra ID
- **Cons**: claude.ai's OAuth client must work against Entra ID's OIDC discovery and a pre-registered client, since Entra ID has no dynamic client registration

### 2. Menlo as its own OAuth server that passes sign-in to Entra ID

- **Pros**: Menlo controls the whole flow, including dynamic client registration
- **Cons**: Menlo would issue, sign and store tokens, which is a security surface the household app does not otherwise carry

## Consequences

- Entra needs an exposed scope on Menlo's app registration and a separate client for Claude ([Connect Claude to Menlo](../guides/connect-claude-howto.md)).
- Anything in front of Menlo, such as Cloudflare Access or a WAF rule, must let `/mcp` and `/.well-known/oauth-protected-resource` through, because claude.ai's servers call them.
