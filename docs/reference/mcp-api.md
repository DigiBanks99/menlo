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

Menlo offers 56 tools. The ones that change a budget share one convention, described first; the proposal tools, the reads, the home loan tools, the tool for product groups and the two tools that make and delete a whole budget follow. The names, descriptions and parameter help are in `src/api/Menlo.Api/Mcp` (`BudgetListTools`, `BudgetProposalTools`, `BudgetTools`, `HomeLoanTools`, `MenloTools`, `PurchaseTools`). Every tool calls the same handlers as the JSON endpoints, as the signed-in member.

Call the `list_*` tools and `get_budget` first to get IDs. `direction` is `income` or `expense`, and `lineType` is `fixed`, `variable`, `provision` or `event`. A `fixed` line has the same amount every month, a `variable` line is spending that moves from month to month, a `provision` line is a yearly amount set aside, and an `event` line has amounts in only the months chosen for it. A line's direction, payers and beneficiary are not changed after it is added; `change_payers` changes who pays from a month.

### The list convention

Every tool that changes a budget, apart from the [home loan tools](#the-home-loan) and the two that [make and delete a budget](#making-and-deleting-a-budget), takes `{ year, version, items }`, with the tool's own fields in each item.

- `year` is the calendar year of the budget. A year with no budget is refused with `Budget.NotFound`: make it with `create_budget`.
- `version` is an opaque string: the `version` of `get_budget`, or the `version` the last write answered, so the next call needs no read in between. It is compared with the budget's version when the items are saved, in the same transaction. A `version` that is missing, or isn't the budget's current one, refuses the **whole call** with `Budget.Changed` ("The budget changed since you read it. Call get_budget again. Nothing was saved."), and nothing is saved.
- `items` is a list of at least one item, none of them empty. Each item is checked on its own, against the budget as the items before it left it. The accepted items are saved together in one save, and a refused item changes nothing.

Every such tool answers the same way:

```json
{
  "version": "<the budget's new version>",
  "accepted": 1,
  "refused": 1,
  "items": [
    { "position": 0, "status": "ok", "id": "<id>", "created": true, "months": [{ "month": 3, "planned": 450.0 }] },
    { "position": 1, "status": "refused", "id": "<id>", "code": "Budget.CommitMonthFrozen", "reason": "Month 1 is before the current month. Use the current month or later." }
  ]
}
```

- `items` has an answer for each item, in the order sent. `position` counts from 0.
- `status` is `ok` (saved) or `refused` (nothing changed). A refused item has a `reason` that says how to correct it, and a `code` when the domain refused it. Its `id` is the one it named. Fix the refused items and send them again.
- `created` is `false` when an add found what it names already there. `months` is what the line now plans for each month the item changed, from the current month, where the item sets amounts.
- `version` is the budget's version after the call. A change to a household-owned record only (a beneficiary tag or rental unit) leaves it as it was.
- A frozen month (before the current month, Africa/Johannesburg) is never changed: an item that would change one is refused, or applies to the open months only where its tool says so.

An add whose name already exists in the same place returns the existing record with `created: false`, so an import can be run again. Names are compared trimmed and ignoring case. "The same place" is sibling categories under the same parent (or the root) of that year, beneficiary tags and rental units by name, triggers by name and month, and lines by name in one category; an existing line comes back as it is, even if its other fields differ. An import never marks a category set up: that happens only when a member saves the category's form in Menlo, so `get_budget` lists imported categories as not set up until then.

A failed call, as opposed to refused items, is an MCP tool result with `isError: true`, so Claude can read it. Transport and sign-in failures stay HTTP statuses.

### Tools that change a budget

In the tables, a field with `?` is optional.

#### Categories

| Tool | Item | Notes |
| --- | --- | --- |
| `add_categories` | `{ name, parentId? }` | At the root, or under a root category; two levels only. A category that has lines can't have subcategories. |
| `change_categories` | `{ categoryId, name?, parentId?, toRoot? }` | Give at least one, and not both `parentId` and `toRoot`. A category keeps its id and lines. |
| `remove_categories` | category id | Only an empty category: no lines, no subcategories and no unsorted splits. |

#### Household records

These belong to the household, not to a year; `year` and `version` name the budget the version is read from.

| Tool | Item | Notes |
| --- | --- | --- |
| `add_beneficiary_tags` | `{ name }` | Stand-ins for people who don't sign in, such as a child. |
| `rename_beneficiary_tags` | `{ tagId, name }` | A tag once per list. |
| `add_rental_units` | `{ name }` | The parts of the property let to a tenant. |
| `rename_rental_units` | `{ rentalUnitId, name }` | A unit once per list. |

#### Payslips

| Tool | Item | Notes |
| --- | --- | --- |
| `add_payslips` | `{ ownerId, name, categoryId? }` | Made with its net pay line, `<name> net pay`, whose amounts Menlo works out from the payslip's lines, so don't commit amounts to it. Without `categoryId` it goes with the other payslips' net pay (the category holding the most of them, then by name), or, for the budget's first payslip, in the root category "Payslips", made when the budget has none. The answer's `id` is the payslip's. |
| `rename_payslips` | `{ payslipId, name }` | The net pay line is renamed too. |
| `remove_payslips` | payslip id | Refused while it has lines, or while its net pay has payments or an amount in a frozen month. |

Payslip lines are added with `add_lines` and joined to a payslip with `change_lines`. `list_payslips` reads them. A tax line worked out from its payslip's last known tax takes no typed amounts and no percentage, and stays the payslip's tax: the tools refuse them with `Budget.LineFollowsKnownTax`. The cash and the funds that a payslip's package works out take neither, and are refused with `Budget.LineFollowsPackage`. So does the pay that a payslip's hourly rate works out, with `Budget.LineFollowsHourlyRate`. No tool changes a known tax, a package, an hourly rate or its hours; a member does, on the payslip's page.

#### Lines

| Tool | Item | Notes |
| --- | --- | --- |
| `add_lines` | `{ categoryId, name, direction, lineType, payers: [{ userId, percent }], beneficiary: { memberId } or { tagId } or { household: true }, canBeCut, rentalUnitId? }` | In a lowest-level category. Payers are members who have signed in, with whole-number percents adding to 100. `rentalUnitId` ties an income line to a rental unit. No amounts are set here. |
| `change_lines` | `{ lineId, name?, categoryId?, lineType?, canBeCut?, payslipId?, payslipKind?, percentage? }` | What an item leaves out stays. `payslipId` goes with `payslipKind`: `earning`, `companyContribution`, `deductionBeforeTax`, `tax` or `deductionAfterTax`. `percentage` makes a line plan a percentage of a base each month: `{ rate, baseLineId }` follows another line, `{ rate, basePayslipId }` follows a payslip's gross pay (what its earnings lines plan), with exactly one base and a rate from 0 to 100 with up to four decimals. It follows its base through any chain in the same save, an override still wins in its month, and an event line as base gives an amount only in the event's months. `null` clears it, and the line keeps what it planned as typed amounts. An item is refused for a rate or base that isn't valid (`Budget.InvalidPercentage`), a base that isn't in the budget, a line that would follow itself or follow a line that follows it (`Budget.PercentageCycle`, naming the chain), and an event line or a payslip's net pay as the follower. A line already in a payslip can't move to another: it is refused with `Budget.PayslipLineCannotMove`, so remove the line and add it again on the right payslip. |
| `remove_lines` | line id | Refused with payments (Nothing this month goes with the line) or an amount in a frozen month; end the line with `commit_amounts` and `"0"` instead. Refused while other lines follow it (`Budget.LineHasFollowers`, naming them): change or clear their percentages first. |
| `change_payers` | `{ lineId, fromMonth, payers: [{ userId, percent }] }` | The whole split from a month (1 to 12, the current month or later); earlier months keep their payers. It changes no amount. A line can be in the list again for a later month. |
| `set_rental_shares` | `{ lineId, rentalUnitId, percent, fromMonth }` | A rental unit's share of an expense line from a month, 0 to 100, where 0 ends it. The units that share a line can't have more than 100 percent between them in any month. It changes no amount. |

#### Amounts

| Tool | Item | Notes |
| --- | --- | --- |
| `commit_amounts` | `{ lineId, amount }`, with `fromMonth` beside `items` | The monthly amount from `fromMonth` onwards, for fixed, variable and provision lines. `amount` is a decimal string in rands with at most two decimal places, such as `"2200.00"`, and `"0"` ends a line. A `fromMonth` before the current month refuses every item. An event line, and a line with a percentage (change or clear it with `change_lines`), are refused for that item alone. A line is in the list once. For an amount that differs between months, commit the first month's amounts, then the later month's for just those lines (stacked commits). |
| `set_event_amounts` | `{ lineId, month, amount }` | An event line's amount in a month, not below zero. A month that has one is replaced. |
| `remove_event_amounts` | `{ lineId, month }` | The month is R0 again; a month with no amount is refused. |
| `set_overrides` | `{ lineId, month, amount }` | One month's amount, whatever the line's other amounts and changes would make it. |
| `remove_overrides` | `{ lineId, month }` | The month has its calculated amount again; a month with no override is refused. |
| `add_yearly_changes` | `{ lineId, fromMonth, percent or amount }` | A change the line gets every year from a month, such as +7% from July. A line that follows inflation stops following it. |
| `remove_yearly_changes` | yearly change id | Ids from a line's `yearlyChanges` in `get_budget`. |
| `add_seasonal_variations` | `{ lineId, months, percent or amount }` | For a line that differs from its monthly amount in only some months (`months` 1 to 12, none twice). A month before the current month is left alone, and an item whose months are all before it is refused. The same months at the same rate as a variation on the line answers `created: false`; a different rate stacks. The answer's `id` is the variation's. |
| `remove_seasonal_variations` | variation id | Ids from a line's `seasonalVariations`. |

Give exactly one of `percent` (a number such as `25` for +25%, not below -100) or `amount` (a decimal string in rands with at most two decimal places, negative for a fall). Event lines take amounts only through `set_event_amounts`: `commit_amounts`, `add_seasonal_variations` and `add_conditional_changes` refuse one. A line with a percentage takes no commits, yearly changes, seasonal variations or conditional changes (`Budget.LineIsCalculated`). Each removal by id answers the line's months from the current month, and months before it keep what they planned.

#### Triggers and what follows them

| Tool | Item | Notes |
| --- | --- | --- |
| `add_triggers` | `{ name, expectedMonth }` | Something expected to happen, such as a new job. `expectedMonth` is 1 to 12, not before the current month. A name that exists in the same month answers `created: false`; in another month it is refused, naming that trigger and its month. The answer's `id` is the trigger's. |
| `change_triggers` | `{ triggerId, name?, expectedMonth? }` | Moving a trigger recalculates every line that follows it from the current month; months before it keep their amounts, payers and rental shares. A trigger once per list. |
| `realize_triggers` | trigger id | Marks it as having happened. No month or amount changes. A trigger can't be put back by the agent: the household does that on the triggers page. |
| `remove_triggers` | trigger id | Refused with `Budget.TriggerHasEffects` while a conditional change, triggered who-pays change or triggered rental share follows it, and while a proposal uses it. The reason names the lines and proposals. |
| `add_conditional_changes` | `{ lineId, triggerId, percent or amount }` | The line rises or falls from the trigger's month and moves with the trigger. The same trigger and rate as one on the line answers `created: false`. |
| `remove_conditional_changes` | change id | Ids from a line's `conditionalChanges`. |
| `add_triggered_payers` | `{ lineId, triggerId, payers: [{ userId, percent }] }` | The whole split from the trigger's month, with whole-number percents adding to 100. It changes no amount. A dated `change_payers` that starts in the same month loses to it. |
| `remove_triggered_payers` | effect id | Ids from a line's `triggeredPayers`. |
| `add_triggered_rental_shares` | `{ lineId, triggerId, rentalUnitId, percent }` | A unit's share of an expense line from the trigger's month, 0 to 100. The 100 percent limit counts triggered shares. |
| `remove_triggered_rental_shares` | effect id | Ids from a line's `triggeredRentalShares`. |

Remove a trigger's effects with the three `remove_*` tools above, in earlier calls, before `remove_triggers`. Months before the current month keep who paid and each unit's share when an effect is added or removed.

### Proposals

A proposal is a set of changes the household is considering, described in [Staging changes into a proposal](../explanations/budget-domain.md#staging-changes-into-a-proposal). A member commits or dismisses one in the app: no tool does, and the descriptions of `list_proposals`, `add_proposals` and `add_proposal_changes` tell Claude so, and not to make the same changes in the budget instead unless the member asks. Every item names its proposal. The tools don't read or change which proposal a member is working on or has switched on, and none of them changes what the budget plans.

The two reads:

| Tool | Input | Result |
| --- | --- | --- |
| `list_proposals` | `{ year }` | `{ version, proposals: [{ id, name, changes, suggestion? }] }`, by name. A change is in the shape of the JSON endpoint's, with its `id` and `kind`. `suggestion` is on a proposal the agent wrote: `{ trigger, lineId, band, reason, workedOn }`. |
| `preview_proposals` | `{ year, proposalIds }` | The budget with the proposals applied in that order; nothing is saved. `proposals`: `[{ id, name, applied, conflict? }]`, where one that clashes with a proposal before it is not applied and its `conflict` names the other proposal, the line or trigger and the months. `lines`: every line the applied proposals change, `{ lineId, name, direction, months, storedMonths?, proposalId? }`, where a line a proposal adds has its `proposalId` and no `storedMonths`. `previewed` and `stored`: the totals of the household, every member and every rental unit with the proposals and as the budget is, each in the shape of `get_totals`. An unknown proposal is a failed call. |

The tools that write follow the list convention, and take the `version` of `list_proposals` or `get_budget`:

| Tool | Item | Notes |
| --- | --- | --- |
| `add_proposals` | `{ name }` | An empty proposal. Two can have the same name, so a second call makes another. |
| `rename_proposals` | `{ proposalId, name }` | |
| `add_proposal_changes` | `{ proposalId, kind, ... }` | Every kind of change, with the fields the `kind` needs, as `POST …/proposals/{id}/changes` takes them, except that `amount` is a decimal string. The answer's `id` is the change's. For a `newLine` it is also the line's id, and for a `newTrigger` the trigger's, which later changes in the same proposal use, in a later call. |
| `change_proposal_changes` | `{ proposalId, changeId, ... }` | Only the values to change, in the fields the change was added with; what is left out stays. A `newLine`'s are in `line`: `{ name?, lineType?, payers?, beneficiary? }`. A `removal` has none. An edit that would make the change the same as another in the proposal, such as one for the same line and month, is refused. |
| `remove_proposal_changes` | `{ proposalId, changeId }` | Taking out a new line or trigger also takes out the changes that name it, listed in the answer's `alsoRemoved`. |

### Reads

| Tool | Input | Result |
| --- | --- | --- |
| `who_am_i` | none | `{ userId, displayName, email }` of the matched `User` |
| `list_members` | none | `[{ userId, displayName }]` of the members who have signed in |
| `list_beneficiary_tags` | none | `[{ id, name }]` |
| `list_rental_units` | none | `[{ id, name }]` |
| `list_categories` | `{ year }` | The category tree: `[{ id, name, parentId, children }]` |
| `list_triggers` | `{ year }` | `[{ id, name, expectedMonth, state }]`, earliest month first; `state` says whether the trigger is still expected or has happened |
| `list_payslips` | `{ year }` | `[{ id, name, ownerId, netPay: { lineId, name, months }, lines }]`. `netPay.months` is `[{ month, planned }]`. Each of `lines` is `{ lineId, name, direction, kind, percentage? }`: a payslip line with its kind and, for a line with a percentage, `percentage: { rate, baseLineId?, basePayslipId?, baseName }`. The net pay line is not among them, and `get_budget` doesn't show a payslip's lines or kinds. |
| `get_budget` | `{ year, categoryIds?, lineIds? }` | The budget: `categories` (each with `isSetUp`) and their lines, each with its amount for the twelve months (January first, as JSON numbers), its total, its `percentage` when it plans one (`{ rate, baseLineId?, basePayslipId?, baseName }`), seasonal variations, conditional changes, `triggeredPayers` (`{ id, triggerId, payers }`) and `triggeredRentalShares` (`{ id, triggerId, rentalUnitId, percent }`); the `triggers` (earliest month first); and `version`. |
| `get_totals` | `{ year, memberId?, household?, rentalUnitId? }` | Budgeted totals for each month: `{ year, household: [{ month, income, expenses, net }] or null, members: [{ memberId, name, months }], rentalUnits: [{ rentalUnitId, name, months: [{ month, income, expenses, profit }] }] }`. Amounts are rand strings with two decimals. Name at most one of `memberId`, `household: true` and `rentalUnitId`; with none, the answer holds the household, every member who has signed in and every rental unit. A member's income includes the net pay of their payslips. Budgeted figures only, no payments. |

`get_budget` reads everything unless it is narrowed. `categoryIds` brings each category's lines, and its subcategories' too; `lineIds` brings only those lines (in their categories); when both are given a line must match both. An id that isn't in the year's budget is refused with the reason, and nothing is read. `triggers` and `version` always come back whole, and `version` is read in the same load as the rest.

A read of a year with no budget, or of an unknown member or rental unit, is a failed call.

### The home loan

A budget has at most one [home loan](../explanations/budget-domain.md#the-home-loan), so these tools take plain fields and no list. They call the same handlers as the home loan page (`BudgetHomeLoanHandlers`).

| Tool | Input | Result |
| --- | --- | --- |
| `get_home_loan` | `{ year }` | `{ year, version, loan, setup }`, where one of `loan` and `setup` is null |
| `set_up_home_loan` | `{ year, version, owed, owedAtEndOf, monthsLeft, payers, lines?, categoryName?, rentalUnitId?, rentalPercent? }` | As `get_home_loan`, with the budget's new version |
| `remove_home_loan` | `{ year, version }` | `{ year, version, removed: true }`. Marked destructive. |

- `loan` is `{ owed, owedAtEndOf, rate, rateFrom, repayment, repaymentMonth, monthsLeft, lastMonth, lines: [{ kind, lineId, name }], months: [{ month, interest, capital, owedAtEnd }] }`. Amounts are rand strings with two decimals, and months are written as `"2026-12"`. `repayment` and `repaymentMonth` are null when the year has no repayment left.
- `setup` is what the loan can be set up with: `{ months, problem, rates: [{ percent, countsFrom }], lines: [{ lineId, name }] }`. `months` are the months at the end of which the loan can be owed, and `problem` says why there are none.
- `owed` is a decimal string and `owedAtEndOf` a month such as `"2026-12"`. `payers` is `[{ userId, percent }]`, who pays for the new lines.
- `lines` is `[{ kind, lineId?, amount? }]`, each `kind` once: `interest`, `capital`, `extraPayments`, `homeownersInsurance`, `bondInsurance` or `monthlyFee`. With a `lineId` the loan uses that line; without one a new line is made, with `amount` each month. The interest and the capital are always there and take no `amount`. Another kind that is left out has no line.
- `rentalUnitId` and `rentalPercent` go together.
- `version` is checked as the list tools check it. A refusal is a failed call with the domain's code and reason, and an input that can't be read is a failed call that names the field. Nothing is saved then.
- The interest rate is the one in Settings, which no tool changes. Without one the loan is refused with `Budget.HomeLoanRateMissing`.

### Product groups

The [groups of products](purchases.md#sorting-items-into-products) belong to the household and to no budget, so the tool takes no `year` and no `version`.

| Tool | Input | Result |
| --- | --- | --- |
| `add_product_groups` | `{ names }`, 1 to 50 names of up to 100 characters | `{ names: [{ name, added }], groups }`. `names` has an answer for each name, in the order sent: `added` is `false` for a group that existed already, whatever the case of its letters, and `name` is what the group is called. `groups` has the names of all the groups. |

A repeated call adds nothing. A name that can't be used refuses the whole call. The tool needs a member who can edit the budget (`CanEditBudget`), and refuses others with `Auth.CannotEdit`. A member renames and joins groups in the app.

### Making and deleting a budget

| Tool | Input | Result |
| --- | --- | --- |
| `create_budget` | `{ year }` | `{ id, year, version }`. A year that has a budget is refused with `Budget.YearTaken`. |
| `delete_budget` | `{ year, version }` | `{ year, deleted: true }`. Marked destructive. |

`delete_budget` calls the same handler as `DELETE /api/budgets/{year}`, after the same version check as the list tools: a missing or stale `version` is refused with `Budget.Changed` and nothing is deleted. It is refused with `Budget.HasPayments` when any line has a payment, and with `Budget.YearStarted` when the year has started. It deletes the categories, lines, payslips, triggers and proposals; beneficiary tags and rental units stay. See [Deleting a budget](../explanations/budget-domain.md#deleting-a-budget).
