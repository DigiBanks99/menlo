using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class BudgetEntityTypeConfiguration : IEntityTypeConfiguration<BudgetAggregate>
{
    /// <summary>The name of the unique index that keeps one budget per year.</summary>
    public const string YearIndexName = "ix_budgets_year";

    public void Configure(EntityTypeBuilder<BudgetAggregate> builder)
    {
        builder.ToTable("budgets", "budget");

        builder.HasKey(budget => budget.Id);

        builder.Property(budget => budget.Id)
            .ValueGeneratedNever();

        builder.Property(budget => budget.Year)
            .IsRequired();

        builder.Property(budget => budget.CreatedBy)
            .IsRequired(false);

        builder.Property(budget => budget.CreatedAt)
            .IsRequired(false);

        builder.Property(budget => budget.ModifiedBy)
            .IsRequired(false);

        builder.Property(budget => budget.ModifiedAt)
            .IsRequired(false);

        builder.HasIndex(budget => budget.Year)
            .IsUnique()
            .HasDatabaseName(YearIndexName);

        // A budget is always loaded with its categories, so its rules can see the whole tree
        builder.HasMany(budget => budget.Categories)
            .WithOne()
            .HasForeignKey(category => category.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.Categories)
            .AutoInclude();

        // ... and with its lines, which carry their payers
        builder.HasMany(budget => budget.Lines)
            .WithOne()
            .HasForeignKey(line => line.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.Lines)
            .AutoInclude();

        // ... and its payslips, whose lines are among the lines
        builder.HasMany(budget => budget.Payslips)
            .WithOne()
            .HasForeignKey(payslip => payslip.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.Payslips)
            .AutoInclude();

        // ... and its triggers, which the lines' conditional changes will follow
        builder.HasMany(budget => budget.Triggers)
            .WithOne()
            .HasForeignKey(trigger => trigger.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.Triggers)
            .AutoInclude();

        // ... and its proposals, kept apart from the plan until they are committed
        builder.HasMany(budget => budget.Proposals)
            .WithOne()
            .HasForeignKey(proposal => proposal.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.Proposals)
            .AutoInclude();

        // ... and what it remembers of the suggestions members dismissed
        builder.HasMany(budget => budget.DismissedSuggestions)
            .WithOne()
            .HasForeignKey(dismissed => dismissed.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(budget => budget.DismissedSuggestions)
            .AutoInclude();

        builder.Ignore(budget => budget.DomainEvents);
    }
}
