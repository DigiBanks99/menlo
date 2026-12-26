using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Common.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace Menlo.Application.Tests.Common;

/// <summary>
/// Tests the full migration lifecycle including rollback, exercising InitialCreate.Down().
/// Uses its own container to avoid interfering with the shared Persistence fixture.
/// </summary>
public sealed class MigrationTests : IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .Build();

    private IHost _host = null!;

    [Before(Test)]
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Production
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:menlo"] = $"{_container.GetConnectionString()};SSL Mode=Disable"
        });

        builder.AddMenloApplication();
        builder.Services.AddScoped<IAuditStampFactory, TestAuditStampFactory>();
        builder.Services.AddScoped<ISoftDeleteStampFactory, TestSoftDeleteStampFactory>();

        _host = builder.Build();

        using IServiceScope scope = _host.Services.CreateScope();
        await scope.ServiceProvider
            .GetRequiredService<MenloDbContext>()
            .Database.MigrateAsync(TestContext.Current!.Execution.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        // _host is null when setup failed before building it; don't hide that failure behind a NullReferenceException.
        if (_host is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else
        {
            _host?.Dispose();
        }
        await _container.DisposeAsync();
    }

    [Test]
    public async Task GivenMigratedDatabase_WhenRolledBackToBaseline_ThenMigrationsTableIsEmpty()
    {
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        // Act - rollback all migrations (exercises InitialCreate.Down())
        await migrator.MigrateAsync("0", TestContext.Current!.Execution.CancellationToken);

        // Assert - no applied migrations remain
        IEnumerable<string> applied = await ctx.Database.GetAppliedMigrationsAsync(TestContext.Current!.Execution.CancellationToken);
        ItShouldHaveNoAppliedMigrations(applied);
    }

    [Test]
    public async Task GivenHouseholdScopedData_WhenUpgradingToRemoveHouseholds_ThenOnlyUsersSurvive()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(PreviousMigration, ct);
        Guid userId = await SeedHouseholdScopedDataAsync(ctx, ct);

        await migrator.MigrateAsync(RemoveHouseholdsMigration, ct);

        await ItShouldHaveKeptTheUser(ctx, userId, ct);
        await ItShouldHaveDroppedEveryHouseholdScopedRow(ctx, ct);
        await ItShouldHaveDroppedTheHouseholdSchema(ctx, ct);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenNoShippedBudgetTablesAreLeft()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        await ItShouldHaveNoShippedBudgetTablesOrSchema(ctx, ct);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheBudgetsTableKeepsOneBudgetPerYear()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ctx.Database
            .SqlQuery<string>($@"SELECT column_name AS ""Value"" FROM information_schema.columns
                WHERE table_schema = 'budget' AND table_name = 'budgets' ORDER BY column_name")
            .ToListAsync(ct);
        long uniqueYearIndexes = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM pg_indexes
                WHERE schemaname = 'budget' AND tablename = 'budgets' AND indexname = 'ix_budgets_year'
                  AND indexdef LIKE 'CREATE UNIQUE INDEX%(year)'")
            .SingleAsync(ct);

        ItShouldHaveTheBudgetColumns();
        ItShouldHaveAUniqueIndexOnTheYear();

        void ItShouldHaveTheBudgetColumns() => columns.ShouldBe(
            ["created_at", "created_by", "id", "modified_at", "modified_by", "year"]);

        void ItShouldHaveAUniqueIndexOnTheYear() => uniqueYearIndexes.ShouldBe(1);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheCategoriesTableHangsOffItsBudget()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ctx.Database
            .SqlQuery<string>($@"SELECT column_name AS ""Value"" FROM information_schema.columns
                WHERE table_schema = 'budget' AND table_name = 'categories' ORDER BY column_name")
            .ToListAsync(ct);
        List<string> foreignKeys = await ctx.Database
            .SqlQuery<string>($@"SELECT constraint_name AS ""Value"" FROM information_schema.table_constraints
                WHERE table_schema = 'budget' AND table_name = 'categories' AND constraint_type = 'FOREIGN KEY'
                ORDER BY constraint_name")
            .ToListAsync(ct);

        ItShouldHaveTheCategoryColumns();
        ItShouldPointToItsBudgetAndItsParent();

        void ItShouldHaveTheCategoryColumns() => columns.ShouldBe(
            ["budget_id", "created_at", "created_by", "id", "is_set_up", "modified_at", "modified_by", "name", "parent_id"]);

        void ItShouldPointToItsBudgetAndItsParent() => foreignKeys.ShouldBe(
            ["fk_categories_budgets_budget_id", "fk_categories_categories_parent_id"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddBudgetCategories_ThenOnlyTheBudgetsTableIsLeft()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetsMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables WHERE table_schema = 'budget'")
            .ToListAsync(ct);

        ItShouldHaveDroppedTheCategoriesTable();

        void ItShouldHaveDroppedTheCategoriesTable() => tables.ShouldBe(["budgets"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheRentalUnitsTableHoldsANameUpTo100Characters()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ctx.Database
            .SqlQuery<string>($@"SELECT column_name AS ""Value"" FROM information_schema.columns
                WHERE table_schema = 'budget' AND table_name = 'rental_units' ORDER BY column_name")
            .ToListAsync(ct);
        int? nameLength = await ctx.Database
            .SqlQuery<int?>($@"SELECT character_maximum_length AS ""Value"" FROM information_schema.columns
                WHERE table_schema = 'budget' AND table_name = 'rental_units' AND column_name = 'name' AND is_nullable = 'NO'")
            .SingleAsync(ct);

        ItShouldHaveTheRentalUnitColumns();
        ItShouldRequireANameOfUpTo100Characters();

        void ItShouldHaveTheRentalUnitColumns() => columns.ShouldBe(
            ["created_at", "created_by", "id", "modified_at", "modified_by", "name"]);

        void ItShouldRequireANameOfUpTo100Characters() => nameLength.ShouldBe(100);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenRentalUnitAndPayslipNamesAreUniqueIgnoringCase()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> indexes = await ctx.Database
            .SqlQuery<string>($@"SELECT indexdef AS ""Value"" FROM pg_indexes
                WHERE schemaname = 'budget' AND indexname IN ('ix_rental_units_name', 'ix_payslips_budget_owner_name')
                ORDER BY indexname")
            .ToListAsync(ct);

        ItShouldHaveTwoUniqueIndexesOnTheLoweredNames();

        void ItShouldHaveTwoUniqueIndexesOnTheLoweredNames()
        {
            indexes.Count.ShouldBe(2);
            indexes[0].ShouldContain("UNIQUE INDEX ix_payslips_budget_owner_name");
            indexes[0].ShouldContain("(budget_id, owner_id, lower((name)::text))");
            indexes[1].ShouldContain("UNIQUE INDEX ix_rental_units_name");
            indexes[1].ShouldContain("(lower((name)::text))");
        }
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheLinesHangOffTheirBudgetCategoryAndPayers()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> lineColumns = await ColumnsAsync(ctx, "lines", ct);
        List<string> lineForeignKeys = await ForeignKeysAsync(ctx, "lines", ct);
        List<string> payerColumns = await ColumnsAsync(ctx, "line_payers", ct);
        List<string> payerForeignKeys = await ForeignKeysAsync(ctx, "line_payers", ct);
        List<string> tagColumns = await ColumnsAsync(ctx, "beneficiary_tags", ct);
        long rentalUnitIndexes = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM pg_indexes
                WHERE schemaname = 'budget' AND tablename = 'lines' AND indexname = 'ix_lines_rental_unit_id'")
            .SingleAsync(ct);

        ItShouldHaveTheLineColumns();
        ItShouldIndexTheRentalUnit();
        ItShouldPointToItsBudgetCategoryBeneficiaryTagMemberAndRentalUnit();
        ItShouldHaveThePayerColumns();
        ItShouldPointToItsLineAndUser();
        ItShouldHaveTheTagColumns();

        void ItShouldHaveTheLineColumns() => lineColumns.ShouldBe(
        [
            "beneficiary_kind", "beneficiary_member_id", "beneficiary_tag_id", "budget_id", "can_be_cut", "category_id",
            "copied_from_line_id", "created_at", "created_by", "direction", "id", "line_type", "modified_at",
            "modified_by", "name", "payslip_id", "payslip_kind", "percentage_base_line_id", "percentage_base_payslip_id",
            "percentage_rate", "rental_unit_id", "takes_payments"
        ]);

        void ItShouldPointToItsBudgetCategoryBeneficiaryTagMemberAndRentalUnit() => lineForeignKeys.ShouldBe(
        [
            "fk_lines_beneficiary_tags_beneficiary_tag_id", "fk_lines_budgets_budget_id",
            "fk_lines_categories_category_id", "fk_lines_lines_copied_from_line_id", "fk_lines_lines_percentage_base_line_id",
            "fk_lines_payslips_payslip_id", "fk_lines_payslips_percentage_base_payslip_id",
            "fk_lines_rental_units_rental_unit_id", "fk_lines_users_beneficiary_member_id"
        ]);

        void ItShouldIndexTheRentalUnit() => rentalUnitIndexes.ShouldBe(1);

        void ItShouldHaveThePayerColumns() => payerColumns.ShouldBe(["line_id", "percent", "user_id"]);

        void ItShouldPointToItsLineAndUser() => payerForeignKeys.ShouldBe(
            ["fk_line_payers_lines_line_id", "fk_line_payers_users_user_id"]);

        void ItShouldHaveTheTagColumns() => tagColumns.ShouldBe(
            ["created_at", "created_by", "id", "modified_at", "modified_by", "name"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheDatedChangesAndPlannedAmountsHangOffTheirLine()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> changeColumns = await ColumnsAsync(ctx, "line_changes", ct);
        List<string> changeForeignKeys = await ForeignKeysAsync(ctx, "line_changes", ct);
        List<string> plannedColumns = await ColumnsAsync(ctx, "line_planned_amounts", ct);
        List<string> plannedForeignKeys = await ForeignKeysAsync(ctx, "line_planned_amounts", ct);

        ItShouldHaveTheDatedChangeColumns();
        ItShouldPointEachDatedChangeToItsLine();
        ItShouldHaveThePlannedAmountColumns();
        ItShouldPointEachPlannedAmountToItsLine();

        void ItShouldHaveTheDatedChangeColumns() => changeColumns.ShouldBe(["amount", "line_id", "month"]);

        void ItShouldPointEachDatedChangeToItsLine() => changeForeignKeys.ShouldBe(["fk_line_changes_lines_line_id"]);

        void ItShouldHaveThePlannedAmountColumns() =>
            plannedColumns.ShouldBe(["amount", "calculated_amount", "line_id", "month"]);

        void ItShouldPointEachPlannedAmountToItsLine() =>
            plannedForeignKeys.ShouldBe(["fk_line_planned_amounts_lines_line_id"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddBudgetPlan_ThenThePlanTablesAndSetUpColumnAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetLinesMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);
        List<string> categoryColumns = await ColumnsAsync(ctx, "categories", ct);

        ItShouldHaveDroppedThePlanTables();
        ItShouldHaveDroppedTheSetUpColumn();

        void ItShouldHaveDroppedThePlanTables() =>
            tables.ShouldBe(["beneficiary_tags", "budgets", "categories", "line_payers", "lines", "rental_units"]);

        void ItShouldHaveDroppedTheSetUpColumn() => categoryColumns.ShouldNotContain("is_set_up");
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenThePaymentsHangOffTheirBudgetAndMemberAndTheSplitsOffTheirPayment()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> paymentColumns = await ColumnsAsync(ctx, "payments", ct);
        List<string> paymentForeignKeys = await ForeignKeysAsync(ctx, "payments", ct);
        List<string> splitColumns = await ColumnsAsync(ctx, "payment_splits", ct);
        List<string> splitForeignKeys = await ForeignKeysAsync(ctx, "payment_splits", ct);

        ItShouldHaveThePaymentColumns();
        ItShouldPointToItsBudgetAndMember();
        ItShouldHaveTheSplitColumns();
        ItShouldPointToItsPaymentLineAndCategory();

        void ItShouldHaveThePaymentColumns() => paymentColumns.ShouldBe(
        [
            "amount", "budget_id", "created_at", "created_by", "date", "id", "kind", "member_id", "modified_at",
            "modified_by", "note"
        ]);

        void ItShouldPointToItsBudgetAndMember() => paymentForeignKeys.ShouldBe(
            ["fk_payments_budgets_budget_id", "fk_payments_users_member_id"]);

        void ItShouldHaveTheSplitColumns() => splitColumns.ShouldBe(["amount", "category_id", "id", "line_id", "payment_id"]);

        void ItShouldPointToItsPaymentLineAndCategory() => splitForeignKeys.ShouldBe(
        [
            "fk_payment_splits_categories_category_id", "fk_payment_splits_lines_line_id",
            "fk_payment_splits_payments_payment_id"
        ]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenThePayslipsHangOffTheirBudgetAndOwner()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "payslips", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "payslips", ct);

        ItShouldHaveThePayslipColumns();
        ItShouldPointToItsBudgetAndOwner();

        void ItShouldHaveThePayslipColumns() => columns.ShouldBe(
        [
            "budget_id", "created_at", "created_by", "id", "modified_at", "modified_by", "name", "net_pay_line_id",
            "owner_id"
        ]);

        void ItShouldPointToItsBudgetAndOwner() => foreignKeys.ShouldBe(
            ["fk_payslips_budgets_budget_id", "fk_payslips_users_owner_id"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheOverridesHangOffTheirLine()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_overrides", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_overrides", ct);

        ItShouldHaveTheOverrideColumns();
        ItShouldPointEachOverrideToItsLine();

        void ItShouldHaveTheOverrideColumns() => columns.ShouldBe(["amount", "line_id", "month"]);

        void ItShouldPointEachOverrideToItsLine() => foreignKeys.ShouldBe(["fk_line_overrides_lines_line_id"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineOverrides_ThenTheOverridesAndCalculatedAmountsAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddPayslipsMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);
        List<string> plannedColumns = await ColumnsAsync(ctx, "line_planned_amounts", ct);

        ItShouldHaveDroppedTheOverridesTable();
        ItShouldHaveDroppedTheCalculatedAmount();

        void ItShouldHaveDroppedTheOverridesTable() => tables.ShouldNotContain("line_overrides");

        void ItShouldHaveDroppedTheCalculatedAmount() => plannedColumns.ShouldBe(["amount", "line_id", "month"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheYearlyChangesHangOffTheirLine()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_yearly_changes", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_yearly_changes", ct);

        ItShouldHaveTheYearlyChangeColumns();
        ItShouldPointEachYearlyChangeToItsLine();

        void ItShouldHaveTheYearlyChangeColumns() => columns.ShouldBe(["amount", "from_month", "id", "line_id", "percent"]);

        void ItShouldPointEachYearlyChangeToItsLine() => foreignKeys.ShouldBe(["fk_line_yearly_changes_lines_line_id"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineYearlyChanges_ThenTheYearlyChangesAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddLineCopiedFromMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        ItShouldHaveDroppedTheYearlyChangesTable();
        ItShouldKeepTheOverridesTable();

        void ItShouldHaveDroppedTheYearlyChangesTable() => tables.ShouldNotContain("line_yearly_changes");

        void ItShouldKeepTheOverridesTable() => tables.ShouldContain("line_overrides");
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheTriggersHangOffTheirBudget()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "triggers", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "triggers", ct);

        ItShouldHaveTheTriggerColumns();
        ItShouldPointEachTriggerToItsBudget();

        void ItShouldHaveTheTriggerColumns() => columns.ShouldBe(
            ["budget_id", "created_at", "created_by", "expected_month", "id", "modified_at", "modified_by", "name", "state"]);

        void ItShouldPointEachTriggerToItsBudget() => foreignKeys.ShouldBe(["fk_triggers_budgets_budget_id"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheConditionalChangesHangOffTheirLineAndTrigger()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_conditional_changes", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_conditional_changes", ct);

        ItShouldHaveTheConditionalChangeColumns();
        ItShouldPointEachChangeToItsLineAndItsTrigger();

        void ItShouldHaveTheConditionalChangeColumns() => columns.ShouldBe(["amount", "id", "line_id", "percent", "trigger_id"]);

        void ItShouldPointEachChangeToItsLineAndItsTrigger() => foreignKeys.ShouldBe(
            ["fk_line_conditional_changes_lines_line_id", "fk_line_conditional_changes_triggers_trigger_id"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheTriggeredEffectsAndKeptMonthsHangOffTheirLine()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> payers = await ColumnsAsync(ctx, "line_triggered_payer_changes", ct);
        List<string> shares = await ColumnsAsync(ctx, "line_triggered_rental_shares", ct);
        List<string> keptPayers = await ColumnsAsync(ctx, "line_kept_payers", ct);
        List<string> keptShares = await ColumnsAsync(ctx, "line_kept_rental_shares", ct);
        List<string> payerKeys = await ForeignKeysAsync(ctx, "line_triggered_payer_changes", ct);

        ItShouldHaveTheTriggeredPayerColumns();
        ItShouldHaveTheTriggeredShareColumns();
        ItShouldHaveTheKeptMonthColumns();
        ItShouldPointEachTriggeredPayerToItsLineTriggerAndMember();

        void ItShouldHaveTheTriggeredPayerColumns() => payers.ShouldBe(["change_id", "line_id", "percent", "sequence", "trigger_id", "user_id"]);

        void ItShouldHaveTheTriggeredShareColumns() => shares.ShouldBe(["id", "line_id", "percent", "rental_unit_id", "sequence", "trigger_id"]);

        void ItShouldHaveTheKeptMonthColumns()
        {
            keptPayers.ShouldBe(["line_id", "month", "percent", "user_id"]);
            keptShares.ShouldBe(["line_id", "month", "percent", "rental_unit_id"]);
        }

        void ItShouldPointEachTriggeredPayerToItsLineTriggerAndMember() => payerKeys.ShouldBe(
            [
                "fk_line_triggered_payer_changes_lines_line_id",
                "fk_line_triggered_payer_changes_triggers_trigger_id",
                "fk_line_triggered_payer_changes_users_user_id"
            ]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheFoldedTriggersAndProposalChangesHangOffTheirBudget()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> triggers = await ColumnsAsync(ctx, "folded_triggers", ct);
        List<string> triggerKeys = await ForeignKeysAsync(ctx, "folded_triggers", ct);
        List<string> changes = await ColumnsAsync(ctx, "folded_proposal_changes", ct);
        List<string> changePayers = await ColumnsAsync(ctx, "folded_proposal_change_payers", ct);
        List<string> changeKeys = await ForeignKeysAsync(ctx, "folded_proposal_changes", ct);
        List<string> changeChecks = await ChecksAsync(ctx, "folded_proposal_changes", ct);

        ItShouldHaveTheFoldedTriggerColumnsWithNoKeyToTheSourceTrigger();
        ItShouldHaveTheProposalChangeColumns();
        ItShouldPointEachRecordToItsBudgetProposalAndFoldedTrigger();

        void ItShouldHaveTheFoldedTriggerColumnsWithNoKeyToTheSourceTrigger()
        {
            triggers.ShouldBe(["budget_id", "created_at", "created_by", "expected_month", "id", "modified_at", "modified_by", "name", "source_trigger_id"]);
            triggerKeys.ShouldBe(["fk_folded_triggers_budgets_budget_id"]);
        }

        void ItShouldHaveTheProposalChangeColumns()
        {
            changes.ShouldBe(["amount", "budget_id", "created_at", "created_by", "folded_trigger_id", "id", "kind", "line_id", "modified_at", "modified_by", "percent", "position", "proposal_id", "rental_unit_id"]);
            changePayers.ShouldBe(["folded_proposal_change_id", "percent", "user_id"]);
            changeChecks.ShouldBe(["ck_folded_proposal_changes_percent_or_amount"]);
        }

        void ItShouldPointEachRecordToItsBudgetProposalAndFoldedTrigger() => changeKeys.ShouldBe(
            [
                "fk_folded_proposal_changes_budgets_budget_id",
                "fk_folded_proposal_changes_folded_triggers_folded_trigger_id",
                "fk_folded_proposal_changes_proposals_proposal_id",
                "fk_folded_proposal_changes_rental_units_rental_unit_id"
            ]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheFoldedEffectsAndBasesHangOffTheirLine()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> effects = await ColumnsAsync(ctx, "line_folded_effects", ct);
        List<string> effectKeys = await ForeignKeysAsync(ctx, "line_folded_effects", ct);
        List<string> changes = await ColumnsAsync(ctx, "line_folded_effect_changes", ct);
        List<string> payers = await ColumnsAsync(ctx, "line_folded_effect_payers", ct);
        List<string> shares = await ColumnsAsync(ctx, "line_folded_effect_shares", ct);
        List<string> bases = await ColumnsAsync(ctx, "line_folded_bases", ct);
        List<string> basePayers = await ColumnsAsync(ctx, "line_folded_base_payers", ct);
        List<string> baseShares = await ColumnsAsync(ctx, "line_folded_base_shares", ct);
        List<string> baseShareKeys = await ForeignKeysAsync(ctx, "line_folded_base_shares", ct);
        List<string> checks = await ChecksAsync(ctx, "line_folded_effect_changes", ct);

        ItShouldHaveTheEffectColumns();
        ItShouldPointEachEffectToItsLineAndFoldedTrigger();
        ItShouldHaveTheColumnsOfWhatAnEffectDid();
        ItShouldHaveTheBaseColumns();
        ItShouldPointEachBaseShareToItsBaseAndRentalUnit();
        ItShouldRefuseAChangeWithBothOrNeitherOfAPercentAndAnAmount();

        void ItShouldHaveTheEffectColumns() => effects.ShouldBe(["folded_trigger_id", "line_id"]);

        void ItShouldPointEachEffectToItsLineAndFoldedTrigger() => effectKeys.ShouldBe(
            ["fk_line_folded_effects_folded_triggers_folded_trigger_id", "fk_line_folded_effects_lines_line_id"]);

        void ItShouldHaveTheColumnsOfWhatAnEffectDid()
        {
            changes.ShouldBe(["amount", "folded_trigger_id", "line_id", "percent", "position"]);
            payers.ShouldBe(["folded_trigger_id", "line_id", "percent", "sequence", "user_id"]);
            shares.ShouldBe(["folded_trigger_id", "line_id", "percent", "rental_unit_id", "sequence"]);
        }

        void ItShouldHaveTheBaseColumns()
        {
            bases.ShouldBe(["folded_baseline", "id", "unfolded_baseline"]);
            basePayers.ShouldBe(["folded", "line_id", "percent", "user_id"]);
            baseShares.ShouldBe(["folded_percent", "line_id", "rental_unit_id", "unfolded_percent"]);
        }

        void ItShouldPointEachBaseShareToItsBaseAndRentalUnit() => baseShareKeys.ShouldBe(
            ["fk_line_folded_base_shares_line_folded_bases_line_id", "fk_line_folded_base_shares_rental_units_rental_unit_id"]);

        void ItShouldRefuseAChangeWithBothOrNeitherOfAPercentAndAnAmount() =>
            checks.ShouldBe(["ck_line_folded_effect_changes_percent_or_amount"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddFoldedTriggers_ThenTheFoldedTablesAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddLineTaxRateMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        tables.ShouldNotContain(table => table.Contains("folded"));
        tables.ShouldContain("triggers");
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineConditionalChanges_ThenTheConditionalChangesAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddTriggersMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        tables.ShouldNotContain("line_conditional_changes");
        tables.ShouldContain("triggers");
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheSeasonalVariationsHangOffTheirLineAndRefuseABadRate()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_seasonal_variations", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_seasonal_variations", ct);
        List<string> checks = await ctx.Database
            .SqlQuery<string>($@"SELECT conname AS ""Value"" FROM pg_constraint
                WHERE contype = 'c' AND conrelid = 'budget.line_seasonal_variations'::regclass ORDER BY conname")
            .ToListAsync(ct);

        ItShouldHaveTheSeasonalVariationColumns();
        ItShouldPointEachVariationToItsLine();
        ItShouldRefuseAVariationWithBothOrNeitherOfAPercentageAndAnAmountAndOneWithNoMonths();

        void ItShouldHaveTheSeasonalVariationColumns() => columns.ShouldBe(
            ["amount", "applies_from_month", "id", "line_id", "months", "percent"]);

        void ItShouldPointEachVariationToItsLine() => foreignKeys.ShouldBe(["fk_line_seasonal_variations_lines_line_id"]);

        void ItShouldRefuseAVariationWithBothOrNeitherOfAPercentageAndAnAmountAndOneWithNoMonths() => checks.ShouldBe(
            ["ck_line_seasonal_variations_has_months", "ck_line_seasonal_variations_percent_or_amount"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineSeasonalVariations_ThenTheSeasonalVariationsAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddLineConditionalChangesMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        tables.ShouldNotContain("line_seasonal_variations");
        tables.ShouldContain("line_conditional_changes");
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenTheRentalSharesHangOffTheirLineAndUnitAndRefuseABadPercent()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_rental_shares", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_rental_shares", ct);
        List<string> checks = await ctx.Database
            .SqlQuery<string>($@"SELECT conname AS ""Value"" FROM pg_constraint
                WHERE contype = 'c' AND conrelid = 'budget.line_rental_shares'::regclass ORDER BY conname")
            .ToListAsync(ct);

        ItShouldHaveTheRentalShareColumns();
        ItShouldPointEachShareToItsLineAndItsRentalUnit();
        ItShouldRefuseAPercentOutsideZeroToOneHundred();

        void ItShouldHaveTheRentalShareColumns() => columns.ShouldBe(["from_month", "line_id", "percent", "rental_unit_id"]);

        void ItShouldPointEachShareToItsLineAndItsRentalUnit() => foreignKeys.ShouldBe(
            ["fk_line_rental_shares_lines_line_id", "fk_line_rental_shares_rental_units_rental_unit_id"]);

        void ItShouldRefuseAPercentOutsideZeroToOneHundred() => checks.ShouldBe(["ck_line_rental_shares_percent"]);
    }

    [Test]
    public async Task GivenAnEmptyDatabase_WhenMigrated_ThenThePayerChangesHangOffTheirLineAndMemberAndRefuseABadPercent()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();

        List<string> columns = await ColumnsAsync(ctx, "line_payer_changes", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "line_payer_changes", ct);
        List<string> checks = await ctx.Database
            .SqlQuery<string>($@"SELECT conname AS ""Value"" FROM pg_constraint
                WHERE contype = 'c' AND conrelid = 'budget.line_payer_changes'::regclass ORDER BY conname")
            .ToListAsync(ct);

        columns.ShouldBe(["from_month", "line_id", "percent", "user_id"]);
        foreignKeys.ShouldBe(["fk_line_payer_changes_lines_line_id", "fk_line_payer_changes_users_user_id"]);
        checks.ShouldBe(["ck_line_payer_changes_percent"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddTriggers_ThenTheTriggersAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddLineYearlyChangesMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        tables.ShouldNotContain("triggers");
        tables.ShouldContain("line_yearly_changes");
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineCopiedFrom_ThenOnlyTheLineItCameFromIsGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddLineOverridesMigration, ct);
        List<string> lineColumns = await ColumnsAsync(ctx, "lines", ct);
        List<string> lineForeignKeys = await ForeignKeysAsync(ctx, "lines", ct);

        ItShouldHaveDroppedTheColumn();
        ItShouldHaveDroppedItsForeignKey();
        ItShouldKeepThePayslipColumns();

        void ItShouldHaveDroppedTheColumn() => lineColumns.ShouldNotContain("copied_from_line_id");

        void ItShouldHaveDroppedItsForeignKey() => lineForeignKeys.ShouldNotContain("fk_lines_lines_copied_from_line_id");

        void ItShouldKeepThePayslipColumns() => lineColumns.ShouldContain("payslip_id");
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddPayslips_ThenThePayslipsTableAndLineColumnsAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddPaymentsMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);
        List<string> lineColumns = await ColumnsAsync(ctx, "lines", ct);

        ItShouldHaveDroppedThePayslipsTable();
        ItShouldHaveDroppedThePayslipColumnsOfLines();

        void ItShouldHaveDroppedThePayslipsTable() => tables.ShouldNotContain("payslips");

        void ItShouldHaveDroppedThePayslipColumnsOfLines()
        {
            lineColumns.ShouldNotContain("payslip_id");
            lineColumns.ShouldNotContain("payslip_kind");
        }
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddRentalUnits_ThenOnlyTheRentalUnitsTableIsGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetCategoriesMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        ItShouldKeepTheBudgetsAndCategoriesTables();

        void ItShouldKeepTheBudgetsAndCategoriesTables() => tables.ShouldBe(["budgets", "categories"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddLineRentalUnit_ThenTheLinesKeepNoRentalUnitColumn()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetLinesMigration, ct);
        List<string> columns = await ColumnsAsync(ctx, "lines", ct);
        List<string> foreignKeys = await ForeignKeysAsync(ctx, "lines", ct);

        ItShouldHaveDroppedTheRentalUnitColumnAndItsKey();

        void ItShouldHaveDroppedTheRentalUnitColumnAndItsKey()
        {
            columns.ShouldNotContain("rental_unit_id");
            foreignKeys.ShouldNotContain("fk_lines_rental_units_rental_unit_id");
        }
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddBudgetLines_ThenTheLinePayersLinesAndTagsTablesAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddRentalUnitsMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);

        ItShouldHaveDroppedTheLinePayersLinesAndTagsTables();

        void ItShouldHaveDroppedTheLinePayersLinesAndTagsTables() => tables.ShouldBe(["budgets", "categories", "rental_units"]);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddPayments_ThenThePaymentTablesAndTheTakesPaymentsColumnAreGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetPlanMigration, ct);
        List<string> tables = await ctx.Database
            .SqlQuery<string>($@"SELECT table_name AS ""Value"" FROM information_schema.tables WHERE table_schema = 'budget' ORDER BY table_name")
            .ToListAsync(ct);
        long takesPaymentsColumns = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.columns
                WHERE table_schema = 'budget' AND table_name = 'lines' AND column_name = 'takes_payments'")
            .SingleAsync(ct);

        ItShouldHaveDroppedThePaymentTables();
        ItShouldHaveDroppedTheTakesPaymentsColumn();

        void ItShouldHaveDroppedThePaymentTables() =>
            tables.ShouldBe(
                ["beneficiary_tags", "budgets", "categories", "line_changes", "line_payers", "line_planned_amounts", "lines", "rental_units"]);

        void ItShouldHaveDroppedTheTakesPaymentsColumn() => takesPaymentsColumns.ShouldBe(0);
    }

    [Test]
    public async Task GivenLinesBeforeAddPayments_WhenUpgrading_ThenEveryLineTakesPayments()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(AddBudgetPlanMigration, ct);
        Guid budgetId = Guid.NewGuid();
        Guid categoryId = Guid.NewGuid();
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.budgets (id, year) VALUES ({budgetId}, 2031)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.categories (id, budget_id, name) VALUES ({categoryId}, {budgetId}, 'Water')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget.lines (id, budget_id, category_id, name, direction, line_type, can_be_cut, beneficiary_kind)
            VALUES ({Guid.NewGuid()}, {budgetId}, {categoryId}, 'Municipal water', 'Expense', 'Fixed', false, 'Household')", ct);
        await ctx.Database.MigrateAsync(ct);
        long linesNotTakingPayments = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM budget.lines WHERE takes_payments = false")
            .SingleAsync(ct);

        ItShouldTakePaymentsOnTheExistingLine();

        void ItShouldTakePaymentsOnTheExistingLine() => linesNotTakingPayments.ShouldBe(0);
    }

    [Test]
    public async Task GivenATaxRate_WhenUpgradingToPercentages_ThenItFollowsItsOwnPayslipsGrossAtTheSameRateAndKeepsItsPlan()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;
        Guid userId = Guid.NewGuid();
        Guid budgetId = Guid.NewGuid();
        Guid categoryId = Guid.NewGuid();
        Guid netPayId = Guid.NewGuid();
        Guid payslipId = Guid.NewGuid();
        Guid taxId = Guid.NewGuid();

        await migrator.MigrateAsync(AddFoldedTriggersMigration, ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shared.users (id, display_name, email, external_id) VALUES ({userId}, 'Member', 'm@example.test', 'ext-1')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.budgets (id, year) VALUES ({budgetId}, 2031)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.categories (id, budget_id, name) VALUES ({categoryId}, {budgetId}, 'Pay')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget.lines (id, budget_id, category_id, name, direction, line_type, can_be_cut, beneficiary_kind)
            VALUES ({netPayId}, {budgetId}, {categoryId}, 'Net', 'Income', 'Variable', false, 'Household')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget.payslips (id, budget_id, name, net_pay_line_id, owner_id)
            VALUES ({payslipId}, {budgetId}, 'Main', {netPayId}, {userId})", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget.lines (id, budget_id, category_id, name, direction, line_type, can_be_cut, beneficiary_kind, payslip_id, payslip_kind, tax_rate)
            VALUES ({taxId}, {budgetId}, {categoryId}, 'PAYE', 'Expense', 'Fixed', false, 'Household', {payslipId}, 'Tax', 32.8002)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.line_planned_amounts (line_id, month, amount, calculated_amount) VALUES ({taxId}, 1, 3280.02, 3280.02)", ct);
        await ctx.Database.MigrateAsync(ct);
        string stored = await ctx.Database
            .SqlQuery<string>($@"SELECT percentage_rate::text || '|' || coalesce(percentage_base_line_id::text, '-') || '|' || coalesce(percentage_base_payslip_id::text, '-') AS ""Value""
                FROM budget.lines WHERE id = {taxId}")
            .SingleAsync(ct);
        decimal planned = await ctx.Database
            .SqlQuery<decimal>($@"SELECT amount AS ""Value"" FROM budget.line_planned_amounts WHERE line_id = {taxId} AND month = 1")
            .SingleAsync(ct);
        long taxRateColumns = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.columns WHERE table_name = 'lines' AND column_name = 'tax_rate'")
            .SingleAsync(ct);

        ItShouldFollowItsOwnPayslipsGrossAtTheSameRate();
        ItShouldNotRecalculateWhatWasPlanned();
        ItShouldDropTheTaxRateColumn();

        void ItShouldFollowItsOwnPayslipsGrossAtTheSameRate() => stored.ShouldBe($"32.8002|-|{payslipId}");
        void ItShouldNotRecalculateWhatWasPlanned() => planned.ShouldBe(3280.02m);
        void ItShouldDropTheTaxRateColumn() => taxRateColumns.ShouldBe(0);
    }

    [Test]
    public async Task GivenARememberedSuggestion_WhenUpgradingToDismissedSuggestions_ThenTheRowIsKeptUnderTheNewName()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;
        Guid budgetId = Guid.NewGuid();
        Guid lineId = Guid.NewGuid();

        await migrator.MigrateAsync(AddSuggestionNetsMigration, ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget.budgets (id, year) VALUES ({budgetId}, 2032)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget.dropped_suggestions (budget_id, line_id, trigger, band)
            VALUES ({budgetId}, {lineId}, 'VariableOverTrend', 'Worse')", ct);
        await ctx.Database.MigrateAsync(ct);
        string? band = await ctx.Database
            .SqlQuery<string>($@"SELECT band AS ""Value"" FROM budget.dismissed_suggestions WHERE budget_id = {budgetId} AND line_id = {lineId}")
            .SingleOrDefaultAsync(ct);
        long oldTables = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.tables WHERE table_name = 'dropped_suggestions'")
            .SingleAsync(ct);

        ItShouldHaveKeptTheRow();
        ItShouldHaveNoTableUnderTheOldName();

        void ItShouldHaveKeptTheRow() => band.ShouldBe("Worse");
        void ItShouldHaveNoTableUnderTheOldName() => oldTables.ShouldBe(0);
    }

    [Test]
    public async Task GivenAMigratedDatabase_WhenRolledBackBeforeAddBudgets_ThenTheBudgetSchemaIsGone()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(RemoveShippedBudgetMigration, ct);
        long schemas = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.schemata WHERE schema_name = 'budget'")
            .SingleAsync(ct);

        ItShouldHaveDroppedTheBudgetSchema();

        void ItShouldHaveDroppedTheBudgetSchema() => schemas.ShouldBe(0);
    }

    [Test]
    public async Task GivenBudgetRows_WhenUpgradingToRemoveTheShippedBudget_ThenTheBudgetTablesAreDroppedAndUsersSurvive()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();
        MenloDbContext ctx = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IMigrator migrator = ctx.Database.GetService<IMigrator>()!;

        await migrator.MigrateAsync(RemoveHouseholdsMigration, ct);
        Guid userId = await SeedShippedBudgetAsync(ctx, ct);

        await migrator.MigrateAsync(RemoveShippedBudgetMigration, ct);

        await ItShouldHaveKeptTheUser(ctx, userId, ct);
        await ItShouldHaveNoShippedBudgetTablesOrSchema(ctx, ct);
    }

    private static Task<List<string>> ColumnsAsync(MenloDbContext ctx, string table, CancellationToken ct) => ctx.Database
        .SqlQuery<string>($@"SELECT column_name AS ""Value"" FROM information_schema.columns
            WHERE table_schema = 'budget' AND table_name = {table} ORDER BY column_name")
        .ToListAsync(ct);

    private static Task<List<string>> ChecksAsync(MenloDbContext ctx, string table, CancellationToken ct) => ctx.Database
        .SqlQuery<string>($@"SELECT conname AS ""Value"" FROM pg_constraint
            WHERE contype = 'c' AND conrelid = ('budget.' || {table})::regclass ORDER BY conname")
        .ToListAsync(ct);

    private static Task<List<string>> ForeignKeysAsync(MenloDbContext ctx, string table, CancellationToken ct) => ctx.Database
        .SqlQuery<string>($@"SELECT constraint_name AS ""Value"" FROM information_schema.table_constraints
            WHERE table_schema = 'budget' AND table_name = {table} AND constraint_type = 'FOREIGN KEY'
            ORDER BY constraint_name")
        .ToListAsync(ct);

    private const string PreviousMigration = "20261104121202_MapBudgetItemRealizedAndSpentAmounts";
    private const string RemoveHouseholdsMigration = "20261115112130_RemoveHouseholds";
    private const string RemoveShippedBudgetMigration = "20261128141016_RemoveShippedBudget";
    private const string AddBudgetsMigration = "20261128162354_AddBudgets";
    private const string AddBudgetCategoriesMigration = "20261129045631_AddBudgetCategories";
    private const string AddRentalUnitsMigration = "20261129052704_AddRentalUnits";
    private const string AddBudgetLinesMigration = "20261129093749_AddBudgetLines";
    private const string AddLineRentalUnitMigration = "20261129095403_AddLineRentalUnit";
    private const string AddBudgetPlanMigration = "20261129150120_AddBudgetPlan";
    private const string AddPaymentsMigration = "20261129153712_AddPayments";
    private const string AddPayslipsMigration = "20261129165543_AddPayslips";
    private const string AddTriggersMigration = "20261201044421_AddTriggers";
    private const string AddLineConditionalChangesMigration = "20261201051657_AddLineConditionalChanges";
    private const string AddLineYearlyChangesMigration = "20261201035136_AddLineYearlyChanges";
    private const string AddLineOverridesMigration = "20261130185740_AddLineOverrides";
    private const string AddSuggestionNetsMigration = "20261208054625_AddSuggestionNets";
    private const string AddLineTaxRateMigration = "20261210093803_AddLineTaxRate";
    private const string AddFoldedTriggersMigration = "20261211215953_AddFoldedTriggers";
    private const string AddLineCopiedFromMigration = "20261130191719_AddLineCopiedFrom";

    // A user and a budget with a category and an item, in the schema the shipped budget left behind
    private static async Task<Guid> SeedShippedBudgetAsync(MenloDbContext ctx, CancellationToken ct)
    {
        Guid userId = Guid.NewGuid();
        Guid budgetId = Guid.NewGuid();
        Guid canonicalId = Guid.NewGuid();
        Guid categoryId = Guid.NewGuid();

        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shared.users (id, external_id, email, display_name, is_deleted) VALUES ({userId}, 'migration-user', 'migration@menlo.test', 'Migration User', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.budgets (id, year, status, is_deleted) VALUES ({budgetId}, 2026, 'Active', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.canonical_categories (id, name) VALUES ({canonicalId}, 'Housing')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.budget_categories (id, budget_id, canonical_category_id, name, budget_flow, is_deleted) VALUES ({categoryId}, {budgetId}, {canonicalId}, 'Housing', 'Expense', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget_schema.budget_items (id, budget_id, category_id, month, budget_flow, payer_split, attribution_split, planned_amount, planned_currency, is_manual_override, is_deleted)
            VALUES ({Guid.NewGuid()}, {budgetId}, {categoryId}, 1, 'Expense', '[]', '[]', 100, 'ZAR', false, false)", ct);

        return userId;
    }

    // The new budget has a budgets table of its own, in the budget schema, so only the shipped budget's schema and the
    // tables only it had are checked
    private static async Task ItShouldHaveNoShippedBudgetTablesOrSchema(MenloDbContext ctx, CancellationToken ct)
    {
        long tables = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'budget_schema'
                   OR table_name IN ('budget_categories', 'canonical_categories', 'budget_items')")
            .SingleAsync(ct);
        long schemas = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.schemata WHERE schema_name = 'budget_schema'")
            .SingleAsync(ct);

        tables.ShouldBe(0);
        schemas.ShouldBe(0);
    }

    private static async Task<Guid> SeedHouseholdScopedDataAsync(MenloDbContext ctx, CancellationToken ct)
    {
        Guid householdId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        Guid budgetId = Guid.NewGuid();
        Guid canonicalId = Guid.NewGuid();
        Guid categoryId = Guid.NewGuid();

        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shared.households (id, name, is_deleted) VALUES ({householdId}, 'Test', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shared.users (id, external_id, email, display_name, household_id, is_deleted) VALUES ({userId}, 'migration-user', 'migration@menlo.test', 'Migration User', {householdId}, false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO shared.onboarding_states (id, user_id, created_at, updated_at) VALUES ({Guid.NewGuid()}, {userId}, now(), now())", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.budgets (id, household_id, year, status, is_deleted) VALUES ({budgetId}, {householdId}, 2026, 'Draft', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.canonical_categories (id, name) VALUES ({canonicalId}, 'Housing')", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO budget_schema.budget_categories (id, budget_id, canonical_category_id, name, budget_flow, is_deleted) VALUES ({categoryId}, {budgetId}, {canonicalId}, 'Housing', 'Expense', false)", ct);
        await ctx.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO budget_schema.budget_items (id, budget_id, category_id, month, budget_flow, payer_split, attribution_split, planned_amount, planned_currency, is_manual_override, is_deleted)
            VALUES ({Guid.NewGuid()}, {budgetId}, {categoryId}, 1, 'Expense', '[]', '[]', 100, 'ZAR', false, false)", ct);

        return userId;
    }

    private static async Task ItShouldHaveKeptTheUser(MenloDbContext ctx, Guid userId, CancellationToken ct)
    {
        long users = await ctx.Database
            .SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM shared.users WHERE id = {userId} AND external_id = 'migration-user' AND email = 'migration@menlo.test'")
            .SingleAsync(ct);
        users.ShouldBe(1);
    }

    private static async Task ItShouldHaveDroppedEveryHouseholdScopedRow(MenloDbContext ctx, CancellationToken ct)
    {
        (string Table, FormattableString Sql)[] counts =
        [
            ("budget_items", $"SELECT count(*) AS \"Value\" FROM budget_schema.\"budget_items\""),
            ("budget_categories", $"SELECT count(*) AS \"Value\" FROM budget_schema.\"budget_categories\""),
            ("canonical_categories", $"SELECT count(*) AS \"Value\" FROM budget_schema.\"canonical_categories\""),
            ("budgets", $"SELECT count(*) AS \"Value\" FROM budget_schema.\"budgets\""),
        ];

        foreach ((string table, FormattableString sql) in counts)
        {
            long rows = await ctx.Database.SqlQuery<long>(sql).SingleAsync(ct);
            rows.ShouldBe(0, $"budget_schema.{table} should be empty");
        }
    }

    private static async Task ItShouldHaveDroppedTheHouseholdSchema(MenloDbContext ctx, CancellationToken ct)
    {
        long leftovers = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.columns
                WHERE column_name = 'household_id' AND table_schema IN ('shared', 'budget_schema')")
            .SingleAsync(ct);
        long tables = await ctx.Database
            .SqlQuery<long>($@"SELECT count(*) AS ""Value"" FROM information_schema.tables
                WHERE table_schema = 'shared' AND table_name IN ('households', 'onboarding_states')")
            .SingleAsync(ct);

        leftovers.ShouldBe(0);
        tables.ShouldBe(0);
    }

    private static void ItShouldHaveNoAppliedMigrations(IEnumerable<string> applied)
    {
        applied.ShouldBeEmpty("All migrations should have been rolled back");
    }
}
