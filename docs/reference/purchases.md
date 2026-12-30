# Purchases Reference

A purchase is what was bought with one payment: the shop, the date, the total and the items as the receipt printed them (see the glossary). Saving a receipt as a payment records it. The code is in `src/lib/Menlo.Lib/Purchases/`, `src/lib/Menlo.Application/Purchases/`, `src/api/Menlo.Api/Purchases/` and `src/api/Menlo.Api/Ui/Purchases/`.

## What is kept

**`Purchase`** is the aggregate. A payment has at most one.

| Field       | Holds                                                                                                       |
| ----------- | ----------------------------------------------------------------------------------------------------------- |
| `PaymentId` | The payment it belongs to.                                                                                  |
| `Source`    | Where Menlo learned what was bought: `Receipt`.                                                             |
| `Shop`      | The merchant that was read, or the payment's note when it wasn't. `null` when there is neither.             |
| `ShopKey`   | The shop's `MerchantKey`, the same key [statements](statements.md) use.                                     |
| `Date`      | The payment's date when the receipt was saved.                                                              |
| `IsRefund`  | Whether the payment was a refund, so the items were returned.                                               |
| `Total`     | The payment's amount when the receipt was saved.                                                            |
| `Items`     | At least one `PurchasedItem`, in the order they were printed.                                               |

**`PurchasedItem`** has its `Position` (from 1), `Text`, `Size`, `Price` and `LineId`, the budget line it landed on. An item has a text or a price; the rest may be empty. Prices are positive on a refund too.

Nothing in a purchase has a way to change, so it still adds up as the receipt did after the payment's date, amount or splits change.

### Sizes

`ItemSize.In` finds the size in an item's text: a number with a unit (`450G`, `1.5 L`, `6PK`) or a count (`X6`). When there are several, the last one counts. The text keeps the size as well.

### The line an item landed on

`LandedItem.Of` in `Menlo.Lib.Receipts` works it out when the receipt is saved. It takes the first of these that fits:

1. the line of the split the agent proposed for the item, when the saved payment still has a split on that line;
2. the payment's only line, when all of it is on one line;
3. none.

### What isn't known

A receipt with no items read gives no purchase, so the payment's items aren't known. An item with neither a text nor a price is left out.

## Using it from another feature

`IPurchases` is the contract other features use:

- `Record(NewPurchase)` adds a purchase to the current unit of work. It is saved with the caller's `SaveChangesAsync`, so the payment and its purchase are saved together. It refuses a purchase without items (`PurchaseWithoutItemsError`) and an item with neither a text nor a price (`EmptyPurchasedItemError`).
- `OfPaymentAsync(paymentId)` reads a payment's purchase with its items, or `null`.
- `CountItemsAsync(paymentIds)` answers the purchase and its number of items for each payment that has one.

## Endpoints

Both need a member who can view the budget (`CanViewBudget`) and return `404` while `Features:Budget` is off.

| Endpoint                                              | Does                                                                                  |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------- |
| `GET /api/budgets/{year}/payments/{paymentId}/purchase` | Gets the purchase: `id`, `paymentId`, `source`, `shop`, `date`, `isRefund`, `total` and `items` (each `position`, `text`, `size`, `price` and `lineId`). `404` when the year has no such payment, or the payment's items aren't known. |
| `GET /purchases/receipts/{purchaseId}?view=`          | The receipt page.                                                                     |

The [payment lists](../explanations/budget-domain.md) answer `purchase` on each payment: its `id` and the number of `items`, or `null`.

## The receipt page

The page shows the shop, the date, each item with its text, size and price, and the total. An item without a price says "Price not read", and one without a text says "Text not read". On a refund each item has the badge "Returned" and the total is "Total paid back".

`view` is the path Close goes back to. The link on a payment's row sends the budget page with that payment's row as the fragment, so Close lands on the payment. Anything that isn't a path within Menlo is dropped, and Close then goes to the budget.

## Storage

Purchases are in `purchases.purchases` and their items in `purchases.purchased_items`, keyed by purchase and position. The database deletes a purchase and its items with the payment (`ON DELETE CASCADE`), however the payment goes. When a budget line is removed, the items that landed on it land on none (`ON DELETE SET NULL`).
