# Persistence

Menlo stores its data in PostgreSQL through Entity Framework Core. The database runs on the production VM next to the API, never in a managed cloud database (see [ADR-010](../decisions/adr-010-oracle-cloud-free-tier-vm.md)), and only the API talks to it.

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
| `IPurchaseContext`  | `Purchases`, each loaded with its items, `Products`, `ProductGroups`, `Spellings`, `ItemMatches`, `PutOffTexts`, `TextVectors` and `MatchingRuns`. Features use [`IPurchases`](purchases.md) instead |
| `IStatementContext` | `Statements` (a statement's rows are included when needed, and change only through it) |
| `IGlobalVariableContext` | `GlobalVariableValues`, each with its own `xmin` token. Features use [`IGlobalVariables`](global-variables.md) instead |
| `IInsightsContext` | `PutAwayInsights`, one row for a year and a story's key. `YearInsights`, one row a year with its result as `jsonb`. `InsightsRuns`, one row for each run that ended. `KeptTexts`, one row for each set of facts the model wrote from, with its texts as `jsonb` |

### Schemas

Each bounded context gets its own schema:

- `shared`: users and [global variables](global-variables.md), shared by every context
- `budget`: budgeting
- `financial`: receipts and statements
- `purchases`: what was bought with a payment, and the products it is sorted into
- `insights`: the result of each year, the runs that worked them out, the texts the model wrote and the stories that were put away

The tables, keys and indexes are in each context's entity configurations (`src/lib/Menlo.Application/<Context>/EntityConfigurations/`) and the migrations.

## Column conventions

- **Money** is stored two ways. Budget money (payments, planned amounts, the totals, prices and discounts of purchases, and the amounts and balances of statement rows) is a bare `numeric(18,2)` in rand through `RandMoneyValueConverter`, with no currency column, because the household budget is ZAR only. Older entities map `Money` as an EF Core complex property: a `numeric` amount column and a currency column of at most 3 characters, and keep it. A currency column comes only when a non-rand amount does. Never store money as a floating-point type; a required amount is `numeric(18,2)`, matching `Money`'s two-decimal rounding.
- **Timestamps** are `DateTimeOffset` values in UTC.
- **IDs** are `uuid`, through the value converters.

## Concurrent changes to a budget

A request loads a whole budget, changes it in memory and saves it, so two requests can change the same budget at once. The `budgets` row carries the only concurrency token in a budget: PostgreSQL's `xmin` system column, mapped as the shadow property `xmin` (`BudgetEntityTypeConfiguration.VersionProperty`, column type `xid`), which moves every time the row is written. The categories, lines, payslips, home loan, triggers, proposals, suggestions and what a line owns carry no tokens of their own, and `xmin` is a system column, so the migration adds none.

`BudgetVersionInterceptor` makes a change to anything in a budget a change to the budget: when a save adds, changes or deletes a category, line, payslip, home loan, trigger, proposal, dismissed suggestion or anything a line, proposal change or home loan owns, it marks the loaded budget's `modified_at` as modified, which writes the row and moves the token. A save made against a budget someone else has since saved then writes nothing and throws `DbUpdateConcurrencyException`. It runs before `AuditingInterceptor`, so the budget's own audit stamp follows the write.

The database can refuse a row before it reaches the version check, so `BudgetConflicts.IsConflict` counts a `DbUpdateConcurrencyException` and a unique or foreign key violation in the `budget` schema as a lost race. `BudgetConflictHandling.UseMenloBudgetConflicts`, a middleware that answers only on endpoints marked `RequireBudgetFeature`, answers one: the JSON API answers 409 `Budget.Changed`, and a form on the budget page gets a toast ("Someone else changed the budget. Reload to see their change.") and a `budget-changed` event, with no content, so the open panel keeps what the person typed. Nothing is saved and nothing is tried again. Settings saves a global variable together with the budgets it changes, and answers a lost race itself: the form comes back with 422 and says to try again.

A naming rule that ignores case is backed by a unique index on `lower(name)`, made in SQL by its migration, since EF Core can't model an expression index. The trigram indexes that [purchases](purchases.md#storage) are searched with are made in SQL too.

## Concurrent changes to a statement

A statement's `version` is a number the domain raises with every change to it or its rows, and it is the row's concurrency token. `StatementConflicts.IsConflict` counts a `DbUpdateConcurrencyException` on a statement, and two rows given the same payment (the unique index `ix_statement_rows_payment_id`), as a lost race. `StatementHandlers` answers one with `StatementChangedError`, and nothing is saved.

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

The database has one extension, `pg_trgm`, for the [search for likely products](purchases.md#likely-products). A migration adds it. PostgreSQL trusts it, so the owner of the database can add it without being a superuser.

## Tests

Persistence tests in `src/lib/Menlo.Application.Tests/` run against real PostgreSQL containers through Testcontainers; the EF Core in-memory provider isn't used. See the [Testing guide](../guides/testing-howto.md).
