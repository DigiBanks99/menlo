using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Linq.Expressions;

namespace Menlo.Application.Common;

/// <summary>
/// Maps an entity's <see cref="AuditInfo"/> onto the audit columns, so every auditable entity stores them the same way.
/// </summary>
public static class AuditInfoMapping
{
    /// <summary>
    /// Maps the audit info as a value object stored in the entity's own table, as the
    /// <c>created_by</c>, <c>created_at</c>, <c>modified_by</c> and <c>modified_at</c> columns.
    /// </summary>
    public static EntityTypeBuilder<TEntity> HasAuditInfo<TEntity>(
        this EntityTypeBuilder<TEntity> builder,
        Expression<Func<TEntity, AuditInfo>> auditInfo)
        where TEntity : class
    {
        builder.ComplexProperty(auditInfo, audit =>
        {
            audit.HasField("_audit").UsePropertyAccessMode(PropertyAccessMode.Field);
            audit.Property(a => a.CreatedBy).HasColumnName("created_by").IsRequired(false);
            audit.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired(false);
            audit.Property(a => a.ModifiedBy).HasColumnName("modified_by").IsRequired(false);
            audit.Property(a => a.ModifiedAt).HasColumnName("modified_at").IsRequired(false);
        });
        return builder;
    }
}
