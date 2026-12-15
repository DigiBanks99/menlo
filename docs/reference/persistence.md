# Persistence

Menlo stores its data in PostgreSQL through Entity Framework Core. The database runs on the home server next to the API, never in a cloud-managed service, and only the API talks to it.

To add an entity, configuration, migration or test, follow the `menlo-persistence` skill (`.claude/skills/menlo-persistence/`). This page describes the as-built pieces.

## Projects

- `src/lib/Menlo.Application/` owns EF Core: the DbContext, entity configurations, value converters, interceptors, migrations and slice interfaces.
- `src/api/Menlo.Api/` calls `AddMenloApplication()` at startup and `MigrateDatabaseAsync()` before serving traffic.
- `src/api/Menlo.AppHost/` provisions PostgreSQL for local development with Aspire and supplies the `menlo` connection string.

## `MenloDbContext`

`Menlo.Application.Common.MenloDbContext` is the only DbContext. It:

- applies every `IEntityTypeConfiguration` in the assembly,
- uses snake_case names (`UseSnakeCaseNamingConvention()`),
- registers a value converter for each strongly typed ID in `ConfigureConventions`, so IDs are stored as `uuid`,
- adds an `IsDeleted == false` query filter to every `ISoftDeletable` entity type,
- implements the slice interfaces.

### Slice interfaces

Feature code never takes `MenloDbContext` directly. Each bounded context has a slice interface that exposes only its own `DbSet`s and `SaveChangesAsync`, and `AddMenloApplication()` maps each one to the scoped `MenloDbContext`:

| Interface           | Sets                                                                |
| ------------------- | ------------------------------------------------------------------- |
| `IUserContext`      | `Users`                                                             |
| `IBudgetContext`    | `Budgets` (each loads with its categories and lines, which change only through it), `RentalUnits`, `BeneficiaryTags` |
| `IReceiptContext`   | `Receipts`, `ReceiptPhotos`                                         |

### Schemas

Tables are grouped by bounded context:

| Schema          | Tables                                                                 |
| --------------- | ---------------------------------------------------------------------- |
| `shared`        | `users`                             |
| `budget`        | `budgets` (unique index on `year`: one budget per year; `xmin` is its version), `categories` (each points at its budget and, for a subcategory, at its parent), `rental_units` (household-wide, not tied to a budget; unique index on `lower(name)`), `lines` (each points at its budget and category, and at a member or a beneficiary tag when it is for one, and at a rental unit when it is utility recovery, and at the line of last year's budget it was copied from, if any; a percentage line's `percentage_rate`, 0 to 100, with its base in `percentage_base_line_id` or `percentage_base_payslip_id`, exactly one of them, when it has a percentage), `line_payers` (a line's payers and their shares, pointing at `shared.users`), `line_changes` (a line's dated changes: one amount per month, from that month onwards), `line_yearly_changes` (a line's yearly changes: a percentage or an amount, never both, from a month, with its own ID so it can be removed), `triggers` (each points at its budget: a name, an expected month from 1 to 12 and its state, expected or realized), `proposals` (each points at its budget: a name of up to 90 characters; deleting a proposal deletes it for good, with its changes), `proposal_changes` (a proposal's staged changes: one table for every kind, with the columns of its kind filled; a dated change or event amount has a line, a month and an amount, a conditional change a line, a trigger and a percentage or an amount, a who-pays change a line, a month and payers, and a new line its category, name, direction, type and beneficiary; the line is not a foreign key, since it may be a new line staged in the same proposal; a trigger or category that a change names can't be deleted), `proposal_change_payers` (the payers of a new line or a who-pays change, and their shares, pointing at `shared.users`), `line_conditional_changes` (a line's conditional changes: a percentage or an amount, never both, pointing at the trigger whose month it starts in; a trigger with changes can't be deleted), `line_seasonal_variations` (a line's seasonal variations: a percentage or an amount, never both, in a list of months, with its own ID so it can be removed), `line_rental_shares` (a rental unit's share of an expense line from a month, 0 to 100 percent, keyed by line, rental unit and month and pointing at both; a rental unit that shares a line can't be deleted), `line_triggered_payer_changes` (a line's triggered who-pays changes: a payer's share, 1 to 100 percent, in a split that starts in a trigger's month, pointing at the trigger; a trigger with changes can't be deleted), `line_triggered_rental_shares` (a rental unit's share of an expense line, 0 to 100 percent, from a trigger's month, pointing at the trigger and the rental unit), `line_kept_payers` and `line_kept_rental_shares` (who paid and each unit's share in a month before the current one, kept as planned when a trigger or its effects change; keyed by line and month), `line_overrides` (a line's overrides: an amount that replaces one month's calculated amount), `line_event_amounts` (an event line's amount in each month chosen for it), `line_planned_amounts` (what a line plans for each month the plan has reached, and the calculated amount beneath any override), `beneficiary_tags` (unique index on `lower(name)`), `payments` (each points at its budget and the member who made or received it; deleted for good, not soft-deleted), `payment_splits` (each points at its payment, and at a line or, unsorted, a category; a line or category with splits can't be deleted) |
| `financial`     | `receipts`, `receipt_photos`                                           |

New bounded contexts get their own schema.

## Column conventions

- **Money** is stored two ways. Budget money (payments, and planned amounts) is a bare `numeric(18,2)` in rand through `RandMoneyValueConverter`, with no currency column, because the household budget is ZAR only. Older entities map `Money` as an EF Core complex property: a `numeric` amount column and a currency column of at most 3 characters, and keep it. A currency column comes only when a non-rand amount does. Never store money as a floating-point type; a required amount is `numeric(18,2)`, matching `Money`'s two-decimal rounding.
- **Timestamps** are `DateTimeOffset` values in UTC.
- **IDs** are `uuid`, through the value converters.

## Concurrent changes to a budget

A request loads a whole budget, changes it in memory and saves it, so two requests can change the same budget at once. The `budgets` row carries the only concurrency token: PostgreSQL's `xmin` system column, mapped as the shadow property `xmin` (`BudgetEntityTypeConfiguration.VersionProperty`, column type `xid`), which moves every time the row is written. The categories, lines, payslips, triggers, proposals, suggestions and what a line owns carry no tokens of their own, and `xmin` is a system column, so the migration adds none.

`BudgetVersionInterceptor` makes a change to anything in a budget a change to the budget: when a save adds, changes or deletes a category, line, payslip, trigger, proposal, dismissed suggestion or anything a line or proposal change owns, it marks the loaded budget's `modified_at` as modified, which writes the row and moves the token. A save made against a budget someone else has since saved then writes nothing and throws `DbUpdateConcurrencyException`. It runs before `AuditingInterceptor`, so the budget's own audit stamp follows the write.

The database can refuse a row before it reaches the version check, so `BudgetConflicts.IsConflict` counts a `DbUpdateConcurrencyException` and a unique or foreign key violation in the `budget` schema as a lost race. `BudgetConflictHandling.UseMenloBudgetConflicts`, a middleware that answers only on endpoints marked `RequireBudgetFeature`, answers one: the JSON API answers 409 `Budget.Changed`, and a form on the budget page gets a toast ("Someone else changed the budget. Reload to see their change.") and a `budget-changed` event, with no content, so the open panel keeps what the person typed. Nothing is saved and nothing is tried again.

Unique indexes on `lower(name)` back the naming rules, made in SQL by the migrations, since EF Core can't model an expression index:

| Index | On | Rule |
| --- | --- | --- |
| `ix_beneficiary_tags_name` | `budget.beneficiary_tags (lower(name))` | A tag's name is its own, ignoring case. `BeneficiaryTagHandlers` answers a clash as `BeneficiaryTagNameTakenError`, 409, as it does when its own check finds the name. |
| `ix_categories_budget_parent_name` | `budget.categories (budget_id, coalesce(parent_id, empty uuid), lower(name))` | A category's name is its own among its siblings, ignoring case. A top-level category has no parent, so the index compares it as the empty uuid. |
| `ix_rental_units_name` | `budget.rental_units (lower(name))` | A rental unit's name is its own in the household, ignoring case. `RentalUnitHandlers` answers a clash as `RentalUnitNameTakenError`, 409, as it does when its own check finds the name. |
| `ix_payslips_budget_owner_name` | `budget.payslips (budget_id, owner_id, lower(name))` | A payslip's name is its owner's own within a budget, ignoring case. `Budget.AddPayslip` and `Budget.RenamePayslip` refuse a repeat with `PayslipNameTakenError`, 409; a save that slips past the check is a lost race, answered as `Budget.Changed`. |

## Auditing and soft delete

Two `SaveChangesInterceptor`s apply the domain contracts from [Domain Abstractions](domain-abstractions-api.md) on every save, so feature code never sets audit or delete fields itself.

- `AuditingInterceptor` calls `Audit(factory, AuditOperation.Create)` on each added `IAuditable` entity, and `Audit(factory, AuditOperation.Update)` on each modified one.
- `SoftDeleteInterceptor` turns each deleted `ISoftDeletable` entity into a modification and calls `Delete(factory)` on it, so the row stays in the table.

The auditing interceptor runs first, so a soft delete sets the deleted fields and leaves the modified fields as they were.

### Who the actor is

`AuditStampFactory` (an `IAuditStampFactory`) and `SoftDeleteStampFactory` (an `ISoftDeleteStampFactory`) are separate, immutable classes. Each takes a `UserId` and a `TimeProvider` (tests use `FakeTimeProvider`), and stamps with `TimeProvider.GetUtcNow()`; `AuditStampFactory` can also carry a correlation ID.

DI builds them from the scoped `CurrentUser`, a small holder with no DbContext dependency: the signed-in user's `UserId` when `UserContextMiddleware` has recorded one (see [Authentication API](authentication-api.md)), otherwise the system user, `SystemUser.Id` (`00000000-0000-0000-0000-000000000001`). Code that runs outside a request, such as the demo budget seeding, builds the factory itself with `SystemUser.Id`. Rows written before this carry `Guid.Empty` as their actor; they were left as they were.

The factories are built when the request scope first needs the `DbContext`, so the middleware must run before anything resolves it. A request whose factories are built first is stamped as the system user.

## Connections

`AddMenloApplication()` reads the `menlo` connection string and fails at startup if it is missing. Npgsql pools connections. If the connection string doesn't set an SSL mode, the API sets one:

- `Disable` in Development, or when the host is `localhost`, `127.0.0.1` or `::1`,
- `Require` otherwise.

## Migrations

Migrations live in `src/lib/Menlo.Application/Migrations/`. `MigrateDatabaseAsync()` applies pending migrations at API startup, and a failed migration stops the API from starting. Set `Menlo:SkipMigration` to `true` to skip it.

Create a migration from the repository root:

```sh
dotnet ef migrations add <MigrationName> --project src/lib/Menlo.Application --startup-project src/api/Menlo.Api
```

## Tests

Persistence tests in `src/lib/Menlo.Application.Tests/` run against real PostgreSQL containers through Testcontainers; the EF Core in-memory provider isn't used. See the [Testing guide](../guides/testing-howto.md).
