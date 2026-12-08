using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class RentalUnitEntityTypeConfiguration : IEntityTypeConfiguration<RentalUnit>
{
    /// <summary>
    /// The name of the unique index that keeps a rental unit's name its own in the household, ignoring case. It is an
    /// expression index on <c>lower(name)</c>, which the migration makes in SQL.
    /// </summary>
    public const string NameIndexName = "ix_rental_units_name";

    public void Configure(EntityTypeBuilder<RentalUnit> builder)
    {
        builder.ToTable("rental_units", "budget");

        builder.HasKey(unit => unit.Id);

        builder.Property(unit => unit.Id)
            .ValueGeneratedNever();

        builder.Property(unit => unit.Name)
            .HasMaxLength(RentalUnit.MaxNameLength)
            .IsRequired();

        builder.Property(unit => unit.CreatedBy)
            .IsRequired(false);

        builder.Property(unit => unit.CreatedAt)
            .IsRequired(false);

        builder.Property(unit => unit.ModifiedBy)
            .IsRequired(false);

        builder.Property(unit => unit.ModifiedAt)
            .IsRequired(false);

        builder.Ignore(unit => unit.DomainEvents);
    }
}
