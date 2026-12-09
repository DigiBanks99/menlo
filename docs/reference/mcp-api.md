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
| `list_categories` | `{ year }` | The category tree: `[{ id, name, parentId, children }]` |
| `list_members` | none | `[{ userId, displayName }]` of the members who have signed in |
| `list_beneficiary_tags` | none | `[{ id, name }]` |
| `add_category` | `{ year, name, parentId? }` | `{ id, created }` |
| `add_beneficiary_tag` | `{ name }` | `{ id, created }` |
| `add_line` | `{ year, categoryId, name, direction, lineType, payers: [{ userId, percent }], beneficiary: { memberId } \| { tagId } \| { household: true }, canBeCut }` | `{ id, created }` |
| `commit_amounts` | `{ year, version, fromMonth, changes: [{ lineId, amount }] }` | The recalculated months: `[{ lineId, months: [{ month, planned }] }]` |
| `add_seasonal_variations` | `{ year, version, items: [{ lineId, months, percent \| amount }] }` | One answer per item, in order: `[{ id, lineId, created, months: [{ month, planned }] }]` |
| `add_triggered_changes` | `{ year, version, trigger: { name, expectedMonth }, items: [{ lineId, percent \| amount }] }` | `{ triggerId, triggerCreated, items: [{ id, lineId, created, months: [{ month, planned }] }] }`, one item per item sent, in order |
| `remove_budget_adjustments` | `{ year, version, ids: [id] }` | One answer per distinct id, in order: `[{ id, lineId, kind, months: [{ month, planned }] }]` |
| `get_budget` | `{ year }` | The budget: `categories` (each with `isSetUp`) and their lines, each with its amount for the twelve months (January first), seasonal variations and triggered changes; `triggers` (`id`, `name`, `expectedMonth`, `state`; earliest month first); and `version`, an opaque string that changes whenever the budget is changed, read in the same load as the rest |

The `add_*` tools call the same handlers as the JSON endpoints, as the signed-in member. `direction` is `income` or `expense`, and `lineType` is `fixed`, `variable`, `provision` or `event`. Call the `list_*` tools first to get IDs.

A `fixed` line has the same amount every month, a `variable` line is spending that moves from month to month, and a `provision` line is a yearly amount set aside. An `event` line has its amounts in months chosen in Menlo, so `commit_amounts`, `add_seasonal_variations` and `add_triggered_changes` refuse it and its amounts are entered in the app only. A line's type can't be changed, and adding the same name again returns the existing line. `commit_amounts` answers an `event` line by saying to remove it from the batch and set its amounts in the Menlo app.

An add whose name already exists in the same place returns the existing record's ID with `created: false`, so an import can be run again. Names are compared trimmed and ignoring case. "The same place" means sibling categories under the same parent (or the root) of that year, beneficiary tags by name, and lines in the same category. An existing line is returned as it is, even if its other fields differ. The JSON endpoints still answer `409` for a duplicate.

`commit_amounts` calls the same handler as `POST /api/budgets/{year}/commits`, for any lines of the year in one call. `fromMonth` is 1 to 12 and can't be before the current month (Africa/Johannesburg). `amount` is a decimal string in rands with at most two decimal places, such as `"2200.00"`; more precision, a negative amount or a non-number is a tool error, and `"0"` ends a line from that month. An amount that differs between months is a stacked commit: commit the first month, then commit the later month for just those lines. `version` is the one `get_budget` returned. It is compared with the budget's version when the amounts are saved, in the same transaction, so a change made in between is refused too. A `version` that is missing or isn't the budget's current one is refused with "The budget changed since you read it. Call get_budget again.", and nothing is saved. A commit through the connector never marks a category set up: that happens only when a member saves the category's form in Menlo, so `get_budget` lists every imported category as not set up until then.

`add_seasonal_variations` applies the same rules as `POST /api/budgets/{year}/lines/{lineId}/seasonal-variations`, for any lines of the year in one call, as the signed-in member. Use it for a line whose amount differs from its monthly amount in only some months (`months` are 1 to 12, none twice); use `commit_amounts` for an amount that changes from a month onwards. Give exactly one of `percent` (a number such as `25` for +25%, not below -100) or `amount` (a decimal string in rands with at most two decimal places, negative for a fall, such as `"-150.00"`). A month before the current month is left alone: the variation applies to its open months only, and an item whose months are all before the current month is refused. An item with the same months and the same rate as a variation already on the line is skipped and answered with the existing variation's `id` and `created: false`; a different rate on the same months is added and stacks. `months` in the answer is what the line now plans from the current month to December. `version` works as for `commit_amounts`. It refuses an `event` line, a line the year doesn't have, no months, a repeated month, a `percent` below -100, and both or neither of `percent` and `amount` in the shared refused-batch shape below, so one refused item saves nothing.

`add_triggered_changes` applies the same rules as `POST /api/budgets/{year}/lines/{lineId}/conditional-changes`, for any lines of the year in one call, as the signed-in member. Use it for a change that begins when something happens, such as +10% from the month a new job starts: the line follows the trigger from its month onwards and moves when the trigger moves. One call names one trigger, so several triggers are several calls; `commit_amounts` is for an amount that changes from a month onwards and `add_seasonal_variations` for months that don't depend on something happening. The trigger is found by `name` (trimmed, ignoring case): used if it is expected in `expectedMonth`, created if the budget has none, and the call refused, naming the existing trigger and its month, if the budget has one of that name in another month. `expectedMonth` is 1 to 12 and can't be before the current month (Africa/Johannesburg). Give exactly one of `percent` (a number such as `10` for +10%, not below -100) or `amount` (a decimal string in rands with at most two decimal places, negative for a fall). An item with the same trigger and the same rate as a change already on the line is skipped and answered with the existing change's `id` and `created: false`; a different rate on the same trigger is added and stacks. `months` in the answer is what the line now plans from the current month to December. `version` works as for `commit_amounts`. It refuses an `event` line, a line the year doesn't have, a `percent` below -100, and both or neither of `percent` and `amount` in the shared refused-batch shape below (a trigger problem is listed against the call, with the month), so a refused item or trigger saves nothing, including a trigger the call would have created.

`remove_budget_adjustments` removes seasonal variations and triggered changes by id, the same removals as `DELETE /api/budgets/{year}/lines/{lineId}/seasonal-variations/{id}` and `DELETE /api/budgets/{year}/lines/{lineId}/conditional-changes/{id}`, for any lines of the year in one call, as the signed-in member. It is marked destructive. Use it only for ids read from `get_budget` (a line's `seasonalVariations` and `conditionalChanges`); a correction is a removal followed by `add_seasonal_variations` or `add_triggered_changes`. Each line is recalculated from the current month to December, and months before the current month keep what they planned. `kind` in the answer is `seasonalVariation` or `triggeredChange`, and `months` is what the line now plans from the current month; an id repeated in `ids` is removed and answered once. A trigger is never removed, even when no line follows it any more: triggers are removed in Menlo. `version` works as for `commit_amounts`. An id that is not a seasonal variation or triggered change of that year's budget (unknown, or from another budget) is refused, named in the shared refused-batch shape below with `lineId` and `month` absent, and every such id is listed, so one bad id removes nothing.

A batch with refused items is a tool result with `isError: true` that lists every refused item, not only the first: its text has one line for each (the line, the month where one matters, and the reason) followed by the same list as JSON, `{ "refused": [{ "lineId", "month", "reason" }] }`, and nothing in the batch is saved. `commit_amounts` refuses an `event` line, a line the year doesn't have, and a `fromMonth` that isn't 1 to 12 or is before the current month (listed against each line, with the month) this way.

A domain refusal (a third category level, a category with children, a payer who isn't a member, payers not adding to 100) is a tool result with `isError: true` and the problem code and message. A year with no budget is refused with "Create the budget in Menlo first": the tools never create a budget.

A failed tool call is an MCP result with `isError: true`, so Claude can read it. Transport and sign-in failures stay HTTP statuses.
