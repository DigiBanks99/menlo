# Connect Claude to Menlo

How the owner sets up Entra ID and claude.ai so a member can use Menlo through Claude. The endpoint is described in the [MCP API](../reference/mcp-api.md).

## In Entra ID

### 1. Expose a scope on Menlo's app registration

On the existing Menlo app registration:

1. **Expose an API**: the Application ID URIs are `api://<menlo-client-id>` and `https://<menlo host>/mcp`. In the manifest:

   ```json
   "identifierUris": [
       "api://<menlo-client-id>",
       "https://<menlo host>/mcp"
   ]
   ```

   claude.ai sends the connector's URL as the `resource` of the sign-in request, and Entra ID only accepts it when it is an Application ID URI of the app that owns the scope (otherwise it fails with AADSTS500011). The `https://` URI needs the host's domain to be a verified domain of the tenant.
2. **Add a scope** named `mcp.access`. Who can consent: **Admins and users**. Display name "Use Menlo through Claude", state **Enabled**.
3. **Manifest**: set `api.requestedAccessTokenVersion` to `2`. Menlo expects v2 tokens, whose audience is the client ID and whose issuer is `https://login.microsoftonline.com/<tenant>/v2.0`.

### 2. Register a client for Claude

Use a registration that is only for the connector, such as "Menlo for Claude", or an existing confidential client of the same tenant that already has claude.ai's callback.

1. **New registration**, single tenant. Platform **Web**, redirect URI `https://claude.ai/api/mcp/auth_callback` (the callback in [Anthropic's connector guidance](https://support.claude.com/en/articles/11175166-custom-connectors)).
2. **API permissions**: add delegated `mcp.access` from Menlo's API, plus `openid`, `profile` and `offline_access` from Microsoft Graph, then **Grant admin consent**.
3. **Certificates & secrets**: create a client secret and copy its value.

### 3. Menlo

Set the repository variable `FEATURES_MCP` to `true` and deploy. `Mcp__Audience` defaults to the existing client ID and `Mcp__Scope` to `mcp.access`.

Anything in front of Menlo, such as Cloudflare Access or a WAF rule, must let `/mcp` and `/.well-known/oauth-protected-resource` through.

## In claude.ai

1. Sign in to Menlo in the browser once, so the member has a `User`. The connector finds the member by the token's `oid`, the same value the browser sign-in stores.
2. **Settings → Connectors → Add custom connector**: the URL is `https://<menlo host>/mcp`.
3. **Advanced settings**: the client ID and secret of "Menlo for Claude".
4. **Connect**, sign in with Microsoft and consent. Ask Claude "who am I in Menlo?": it calls `who_am_i` and answers with the member's name.

## Importing a budget

In a chat with the connector on, say which year to import and how to read the workbook: which sheet belongs to which household member, and what each column means. Claude can make the year's budget with `create_budget` when it has none, and can delete a year's budget with `delete_budget` to import it again. Then Claude can:

1. Read what exists with `get_budget`, `list_categories`, `list_members`, `list_beneficiary_tags`, `list_rental_units`, `list_triggers` and `list_payslips`.
2. Add categories, beneficiary tags, rental units, payslips and lines. Adding one that already exists returns the existing one, so a dropped import can be run again.
3. Commit the amounts with `commit_amounts`, one call per start month. A line that is R2,000 from January and R2,200 from March is committed in January and again from March. Only the current month or later can be committed. Event lines get their amounts with `set_event_amounts`, and a single month can be fixed with `set_overrides`.
4. Add what changes the amounts: `add_seasonal_variations` for a line that differs from its monthly amount in only some months (for example +25% in June to August), `add_yearly_changes` for a change that comes round every year, and `add_triggers` with `add_conditional_changes` for lines that rise or fall from a trigger such as a new job in September.
5. Set who pays and rental shares with `change_payers` and `set_rental_shares`, or from a trigger's month with `add_triggered_payers` and `add_triggered_rental_shares`.
6. Correct anything with the matching `remove_*` or `change_*` tool, using the ids Claude read from `get_budget`. A trigger can be removed only once nothing follows it.
7. Compare totals with the workbook using `get_totals` and `get_budget`, and tell you where they differ.

Every tool that changes the budget takes the `version` from `get_budget`, or from the last answer, and answers each item as saved or refused with the reason; Claude fixes the refused items and sends them again. If a member changes the budget in Menlo in between, the call is refused and Claude reads the budget again. The [MCP API](../reference/mcp-api.md) lists every tool.

Review the result in the budget page. An import never marks a category set up, so the set-up checklist in the rail lists every imported category: open each one, check it, and save its form to mark it set up. Fix anything wrong by hand in the page.

## Trying changes out in a proposal

Claude can work out what a change would do before anything changes. Ask it, for example, "what does a holiday of R12,000 in March do to our budget?". Claude can:

1. Read the proposals there are with `list_proposals`, and make one with `add_proposals`.
2. Put changes into it with `add_proposal_changes`, edit them with `change_proposal_changes` and take them out with `remove_proposal_changes`.
3. Work out the result with `preview_proposals`, on its own or with other proposals: the lines that change, the totals of the household, each member and each rental unit, and any proposal that clashes with another.

The proposal and its changes show in the budget page's Proposals section like any other. Only a member commits or dismisses it, there.
