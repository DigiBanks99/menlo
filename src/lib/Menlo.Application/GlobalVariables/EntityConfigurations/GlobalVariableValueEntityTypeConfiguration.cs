using Menlo.Application.Common;
using Menlo.Lib.GlobalVariables.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.GlobalVariables.EntityConfigurations;

public sealed class GlobalVariableValueEntityTypeConfiguration : IEntityTypeConfiguration<GlobalVariableValue>
{
    /// <summary>The index that lets a variable have one value for a date.</summary>
    public const string DateIndexName = "ux_global_variable_values_kind_counts_from";

    /// <summary>
    /// The row's version: PostgreSQL's <c>xmin</c> system column, which moves whenever the row is written.
    /// </summary>
    public const string VersionProperty = "xmin";

    public void Configure(EntityTypeBuilder<GlobalVariableValue> builder)
    {
        builder.ToTable("global_variable_values", "shared");

        builder.HasKey(v => v.Id);

        builder.Property(v => v.Id)
            .ValueGeneratedNever();

        builder.Property(v => v.Kind)
            .HasConversion<string>()
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(v => v.CountsFrom)
            .IsRequired();

        // The entity reads its value from the JSON by its kind, so only the JSON is mapped. A field has no name of its own
        // to give the column.
        builder.Ignore(v => v.Value);
        builder.Property<string>("_json")
            .HasColumnName("value")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property<uint>(VersionProperty)
            .HasColumnType("xid")
            .IsRowVersion();

        builder.HasIndex(v => new { v.Kind, v.CountsFrom })
            .IsUnique()
            .HasDatabaseName(DateIndexName);

        builder.HasAuditInfo(v => v.AuditInfo);
    }
}
