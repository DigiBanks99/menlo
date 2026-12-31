# Purchases Reference

A purchase is what was bought with one payment: the shop, the date, the total and the items as the receipt printed them, or as a member [corrected them](receipts-api.md#correcting-the-items) before saving (see the glossary). Saving a receipt as a payment records it. The code is in `src/lib/Menlo.Lib/Purchases/`, `src/lib/Menlo.Application/Purchases/`, `src/api/Menlo.Api/Purchases/` and `src/api/Menlo.Api/Ui/Purchases/`.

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
| `Discounts` | The discounts on the whole receipt, each with its `Text` and `Amount`.                                      |
| `Items`     | At least one `PurchasedItem`, in the order they were printed.                                               |

**`PurchasedItem`** has its `Position` (from 1), `Text`, `Size`, `Price` (the full price), `Discount` and `LineId`, the budget line it landed on. What was `Paid` for it is the price less the discount. An item has a text or a price; the rest may be empty. Prices and discounts are positive, on a refund too.

Nothing in a purchase has a way to change, so it still adds up as the receipt did after the payment's date, amount or splits change.

### Adding up

`Purchase.Difference` is the full prices, less the discounts on items, less the discounts on the whole receipt, less the total. The purchase adds up when it is R0. It is above R0 when the items come to more than was paid, and below when they come to less. An item without a price counts as R0.

### Sizes

`ItemSize.In` finds the size in an item's text: a number with a unit (`450G`, `1.5 L`, `6PK`) or a count (`X6`). When there are several, the last one counts. The text keeps the size as well.

### The line an item landed on

`LandedItem.Of` in `Menlo.Lib.Receipts` works it out when the receipt is saved, from the checked items. It takes the first of these that fits:

1. the line of the split the agent proposed for the item, when the saved payment still has a split on that line;
2. the payment's only line, when all of it is on one line;
3. none.

### What isn't known

A receipt saved without items gives no purchase, so the payment's items aren't known. An item with neither a text nor a price is left out.

## Sorting items into products

What a shop prints is short and differs by shop, so an item is linked to a product: the thing it is, by the name the household uses. Text and price of the item stay as they were.

| Entity         | Holds                                                                                                            |
| -------------- | ---------------------------------------------------------------------------------------------------------------- |
| `ProductGroup` | A name. There are 22 to begin with, such as Vegetables, Cleaning and Pets, and a member can add more while sorting. |
| `Product`      | A name and at most one group. Names of products, and of groups, are unique whatever the case of their letters.   |
| `Spelling`     | One text at one shop and what it is: a product, or not a product. It also remembers whether a product or group was added with it. |
| `ItemMatch`    | An item's answer: the product or none, the spelling it follows, and its `MatchOrigin` (`KnownSpelling`, `Answer` or `ByHand`). An item without one is unsorted. |
| `PutOffText`   | A text at a shop that a member chose Not now for, and when.                                                      |

- **The same text.** `SpellingText.Of` decides which texts are the same: it takes out every size, joins repeated spaces and ignores case. When no letter or digit would be left, the whole text counts. `TOM PRSV 450G` and `Tom  Prsv 1KG` are the same.
- **The same shop** is the same `ShopKey`. Purchases without a shop count as one shop.
- **An answer** (`ItemSorting.AnswerAsync`) adds the spelling and matches every unsorted item with that text at that shop. An item without a text is never asked about.
- **Not a product** is for lines such as a carrier bag or a discount. The item stays on the receipt, and that text isn't asked about again at that shop.
- **Undo** removes the spelling and unsorts everything that follows it. The product and the group that were added with the answer go too, unless something else uses them.
- **Not now** puts every item with that text at that shop behind the others, for the whole household.
- **Two answers at once.** One spelling can be kept for a text at a shop, so the first answer counts and the second member is told what it was sorted as.

`ItemMatchingWorker` matches unsorted items whose text is known already. It runs in the background when Menlo starts, after a receipt is saved and after an answer, so saving never waits for it. When it fails it logs an error and tries again after a minute.

### Likely products

`IProductSearch.FindAsync(text)` gives the products a text is likely to be: at most ten, each once, the best first, with a score from 0 to 1. A product that is nothing like the text isn't among them. `SpellingSearch` answers it with the `similarity` of PostgreSQL's `pg_trgm`, which counts the groups of three letters that two texts share.

- **The score of a product** is that of its best spelling at any shop, or of its name when that is better.
- **The text that is compared** is `ComparedText.Of`: the text without its size, and without the shop's prefix when it starts with one, such as `PNP` or `CHK`. The prefix stays when nothing else would be left. Capitals don't count. `CHK TOMATO PRESRV 1KG` is compared as `TOMATO PRESRV`.
- **A spelling keeps its compared text**, so it can be indexed. A change to the list of prefixes needs a migration that works out the stored ones again.
- **A text that isn't a product** is never among the likely products.

They are worked out when an item is opened, and only a member's choice matches the item.

### The order

`UnsortedItem.ListOf` lists each text at a shop once, with its newest item. The newest purchase comes first, and within a purchase the order is the receipt's. What was put off comes after everything else, the one that was put off longest ago first.

## The Purchases page

`/purchases` shows one unsorted item at a time: the text as printed, the shop, the date, the size and the price. On a wide screen the list is beside it. Up to ten items have a mark each. With more, the page says "12 of 23" and lists the ten that the open one is among.

"What is it?" starts with the three most likely products, each with its group, and **More** opens the rest of the ten. Choosing one is the answer. When nothing is like the text, only the buttons show:

| Button             | Does                                                                                                    |
| ------------------ | ------------------------------------------------------------------------------------------------------- |
| **Something else** | Searches the products by name. Choosing one is the answer.                                              |
| **It's new**       | Asks for a name and, if the member wants, a group: one from the list or a new one. A name that exists already uses that product. |
| **Not a product**  | Answers that it isn't one.                                                                              |
| **Not now**        | Puts it behind the others.                                                                              |
| **See receipt**    | Opens the receipt page with the item marked. Close comes back to the same item.                         |

After an answer the next item opens, the title takes focus, and a toast says what was sorted and how many items, with Undo. A member who can only view the budget sees the items with See receipt and Next, and no answers.

The state is in the address: `?item={itemId}` opens an item, and `&as=search` or `&as=new` opens a step of it. An item that isn't unsorted any more opens the first one. An item's ID is its purchase's ID and its position, `{purchaseId}-{position}`.

Home has one task for all unsorted items together, such as "8 items to sort" (see [Home's tasks](app-shell.md#homes-tasks)).

## Using it from another feature

`IPurchases` is the contract other features use:

- `Record(NewPurchase)` adds a purchase to the current unit of work. It is saved with the caller's `SaveChangesAsync`, so the payment and its purchase are saved together. It refuses a purchase without items (`PurchaseWithoutItemsError`) and an item with neither a text nor a price (`EmptyPurchasedItemError`).
- `OfPaymentAsync(paymentId)` reads a payment's purchase with its items, or `null`.
- `CountItemsAsync(paymentIds)` answers the purchase, its number of items and its difference for each payment that has one.
- `AnswersOfAsync(purchaseId)` answers what each sorted item of a purchase is, by its position: a product with its name, or not a product. An unsorted item isn't in it.

## Endpoints

All return `404` while `Features:Budget` is off. Reading needs a member who can view the budget (`CanViewBudget`), and the `POST`s one who can edit it (`CanEditBudget`).

| Endpoint                                              | Does                                                                                  |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------- |
| `GET /api/budgets/{year}/payments/{paymentId}/purchase` | Gets the purchase: `id`, `paymentId`, `source`, `shop`, `date`, `isRefund`, `total`, `items` (each `position`, `text`, `size`, `price`, `lineId`, `discount` and `paid`), `discounts` (each `text` and `amount`), `fullPrice`, `discountOnItems`, `discountOnWhole` and `difference`. `404` when the year has no such payment, or the payment's items aren't known. |
| `GET /purchases?item=&as=`                            | The Purchases page, with the likely products of the open item.                        |
| `GET /purchases/products/search?q=`                   | The products with that in their name, as a fragment.                                  |
| `POST /purchases/items/{itemId}/answer`               | Saves an answer: `product` (an ID), or `name` with `group` (an ID) or `new-group`, or `answer=not-a-product`. `422` with the form when a name can't be used. |
| `POST /purchases/items/{itemId}/answer/undo`          | Takes the answer with the ID in `spelling` back.                                      |
| `POST /purchases/items/{itemId}/not-now`              | Puts the item behind the others.                                                      |
| `GET /purchases/receipts/{purchaseId}?view=&item=`    | The receipt page, with an item marked.                                                |

The [payment lists](../explanations/budget-domain.md) answer `purchase` on each payment: its `id`, the number of `items` and the `difference`, or `null`.

## The receipt page

The page shows the shop, the date, each item with its product, text, size and price, and the total. An item without a product says "Not sorted" or "Not a product". An item without a price says "Price not read", and one without a text says "Text not read". An item with a discount shows its full price, the discount and what was paid under its text. On a refund each item has the badge "Returned" and the total is "Total paid back".

When there are discounts, or the receipt doesn't add up, "Items at full price", "Discounts on items" and "Discount on the whole receipt" come before the total. A kind of discount the receipt doesn't have is left out.

A receipt that doesn't add up says so above its items: "Doesn't add up. The items come to R 20.00 more than was paid." The link on the payment's row then has a warning mark with the same text as its label.

`view` is the path Close goes back to. The link on a payment's row sends the budget page with that payment's row as the fragment, so Close lands on the payment. Anything that isn't a path within Menlo is dropped, and Close then goes to the budget.

`item` marks one item with "Your item" and brings it into view. Close then goes back to that item on the Purchases page.

## Storage

Purchases are in `purchases.purchases` and their items in `purchases.purchased_items`, keyed by purchase and position. The discounts on the whole receipt are JSONB on the purchase. Products, their groups, the spellings, the matches and the put-off texts are in the same schema. The database deletes a purchase, its items and their matches with the payment (`ON DELETE CASCADE`), however the payment goes. When a budget line is removed, the items that landed on it land on none (`ON DELETE SET NULL`).

The search for likely products has a GiST index with `gist_trgm_ops` on `products.name` and one on `spellings.compared_text`, which give the closest texts first.
