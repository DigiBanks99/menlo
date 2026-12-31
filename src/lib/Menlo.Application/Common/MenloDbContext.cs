using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Common.ValueConverters;
using Menlo.Application.GlobalVariables;
using Menlo.Application.Insights;
using Menlo.Application.Purchases;
using Menlo.Application.Receipts;
using Menlo.Application.Statements;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.ValueObjects;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Linq.Expressions;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Common;

public sealed class MenloDbContext(DbContextOptions<MenloDbContext> options)
    : DbContext(options), IUserContext, IBudgetContext, IReceiptContext, IStatementContext, IGlobalVariableContext, IInsightsContext, IPurchaseContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptPhoto> ReceiptPhotos => Set<ReceiptPhoto>();
    public DbSet<Statement> Statements => Set<Statement>();

    public DbSet<BudgetAggregate> Budgets => Set<BudgetAggregate>();
    public DbSet<BeneficiaryTag> BeneficiaryTags => Set<BeneficiaryTag>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<RentalUnit> RentalUnits => Set<RentalUnit>();

    public DbSet<GlobalVariableValue> GlobalVariableValues => Set<GlobalVariableValue>();

    public DbSet<PutAwayInsight> PutAwayInsights => Set<PutAwayInsight>();

    public DbSet<Purchase> Purchases => Set<Purchase>();

    public DbSet<YearInsights> YearInsights => Set<YearInsights>();

    public DbSet<InsightsRun> InsightsRuns => Set<InsightsRun>();

    public DbSet<KeptText> KeptTexts => Set<KeptText>();

    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Spelling> Spellings => Set<Spelling>();

    public DbSet<ItemMatch> ItemMatches => Set<ItemMatch>();

    public DbSet<PutOffText> PutOffTexts => Set<PutOffText>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("pg_trgm");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MenloDbContext).Assembly);

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
                continue;

            ParameterExpression parameter = Expression.Parameter(entityType.ClrType, "e");
            BinaryExpression body = Expression.Equal(
                Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted)),
                Expression.Constant(false));
            modelBuilder.Entity(entityType.ClrType)
                .HasQueryFilter(Expression.Lambda(body, parameter));
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder
            .Properties<UserId>()
            .HaveConversion<UserIdValueConverter>();

        configurationBuilder
            .Properties<BudgetId>()
            .HaveConversion<BudgetIdValueConverter>();

        configurationBuilder
            .Properties<ReceiptId>()
            .HaveConversion<ReceiptIdValueConverter>();

        configurationBuilder
            .Properties<StatementId>()
            .HaveConversion<StatementIdValueConverter>();

        configurationBuilder
            .Properties<MerchantKey>()
            .HaveConversion<MerchantKeyValueConverter>();

        configurationBuilder
            .Properties<CategoryId>()
            .HaveConversion<CategoryIdValueConverter>();

        configurationBuilder
            .Properties<RentalUnitId>()
            .HaveConversion<RentalUnitIdValueConverter>();

        configurationBuilder
            .Properties<LineId>()
            .HaveConversion<LineIdValueConverter>();

        configurationBuilder
            .Properties<PaymentId>()
            .HaveConversion<PaymentIdValueConverter>();

        configurationBuilder
            .Properties<PaymentSplitId>()
            .HaveConversion<PaymentSplitIdValueConverter>();

        configurationBuilder
            .Properties<YearlyChangeId>()
            .HaveConversion<YearlyChangeIdValueConverter>();

        configurationBuilder
            .Properties<SeasonalVariationId>()
            .HaveConversion<SeasonalVariationIdValueConverter>();

        configurationBuilder
            .Properties<ConditionalChangeId>()
            .HaveConversion<ConditionalChangeIdValueConverter>();

        configurationBuilder
            .Properties<TriggeredPayerChangeId>()
            .HaveConversion<TriggeredPayerChangeIdValueConverter>();

        configurationBuilder
            .Properties<TriggeredRentalShareId>()
            .HaveConversion<TriggeredRentalShareIdValueConverter>();

        configurationBuilder
            .Properties<TriggerId>()
            .HaveConversion<TriggerIdValueConverter>();

        configurationBuilder
            .Properties<FoldedTriggerId>()
            .HaveConversion<FoldedTriggerIdValueConverter>();

        configurationBuilder
            .Properties<FoldedProposalChangeId>()
            .HaveConversion<FoldedProposalChangeIdValueConverter>();

        configurationBuilder
            .Properties<ProposalId>()
            .HaveConversion<ProposalIdValueConverter>();

        configurationBuilder
            .Properties<ProposalChangeId>()
            .HaveConversion<ProposalChangeIdValueConverter>();

        configurationBuilder
            .Properties<BeneficiaryTagId>()
            .HaveConversion<BeneficiaryTagIdValueConverter>();

        configurationBuilder
            .Properties<PayslipId>()
            .HaveConversion<PayslipIdValueConverter>();

        configurationBuilder
            .Properties<HomeLoanId>()
            .HaveConversion<HomeLoanIdValueConverter>();

        configurationBuilder
            .Properties<HomeLoanWithdrawalId>()
            .HaveConversion<HomeLoanWithdrawalIdValueConverter>();

        configurationBuilder
            .Properties<GlobalVariableValueId>()
            .HaveConversion<GlobalVariableValueIdValueConverter>();

        configurationBuilder
            .Properties<PutAwayInsightId>()
            .HaveConversion<PutAwayInsightIdValueConverter>();

        configurationBuilder
            .Properties<PurchaseId>()
            .HaveConversion<PurchaseIdValueConverter>();

        configurationBuilder
            .Properties<InsightsRunId>()
            .HaveConversion<InsightsRunIdValueConverter>();

        configurationBuilder
            .Properties<ProductId>()
            .HaveConversion<ProductIdValueConverter>();

        configurationBuilder
            .Properties<ProductGroupId>()
            .HaveConversion<ProductGroupIdValueConverter>();

        configurationBuilder
            .Properties<SpellingId>()
            .HaveConversion<SpellingIdValueConverter>();

        configurationBuilder
            .Properties<SpellingText>()
            .HaveConversion<SpellingTextValueConverter>();
    }
}


