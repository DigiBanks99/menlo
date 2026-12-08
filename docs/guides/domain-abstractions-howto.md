# How-to: Use Domain Abstractions

This guide provides practical examples for common tasks when working with the Menlo Domain Abstractions.

## How to Create a Strongly-Typed ID

Use a `readonly record struct` to define an ID. This provides value equality and immutability with zero allocation overhead.

```csharp
public readonly record struct ProductId(Guid Value);
```

## How to Raise a Domain Event

To raise a domain event from within an Aggregate Root, use the `AddDomainEvent` method.

```csharp
public void Publish()
{
    this.IsPublished = true;
    this.AddDomainEvent(new ProductPublished(this.Id));
}
```

**Note:** The `AddDomainEvent` method is generic (`AddDomainEvent<T>(T evt)`) to avoid boxing struct-based events.

## How to Implement Auditing

Implement the `IAuditable` interface on your entity and hold the audit fields as one `AuditInfo` value object. `AuditInfo.Apply` holds the rule: a create sets created and modified from the one stamp, an update sets only modified.

```csharp
public class Product : IEntity<ProductId>, IAuditable
{
    private AuditInfo _audit;

    public ProductId Id { get; private set; }

    // IAuditable implementation
    public AuditInfo AuditInfo => _audit;
    public UserId? CreatedBy => _audit.CreatedBy;
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;
    public UserId? ModifiedBy => _audit.ModifiedBy;
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
```

In the entity's EF configuration, call `builder.HasAuditInfo(product => product.AuditInfo)`. It maps `AuditInfo` as a complex property onto the `created_by`, `created_at`, `modified_by` and `modified_at` columns.

In Menlo's persistence layer, the `Audit` method is typically triggered by EF Core save interceptors using an `IAuditStampFactory` during persistence.

## How to Define a Domain Error

Create a class that derives from `Error` with the code and message you desire. Add the additional properties you require.

```csharp
public class ProductError(string code, string message) : Error(code, message);

public class ProductNotFoundError(ProductId productId)
   : ProductError("Product.NotFound", $"The product {productId} was not found")
{
  public ProductId ProductId { get; } = productId;
}
```

Use these errors with the Result pattern:

```csharp
public Result<Product, ProductError> GetProduct(ProductId id)
{
    // ... logic
    if (product == null)
    {
        return new ProductNotFoundError(id);
    }

    return product;
}
```

## Further Reading

- [Tutorial: Add a Domain vertical slice](../tutorials/domain-abstractions-tutorial.md)
- [Reference: Domain Abstractions](../reference/domain-abstractions-api.md)
