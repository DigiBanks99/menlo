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
| `ProductGroup` | A name. There are 22 to begin with, such as Vegetables, Cleaning and Pets, and a member can add more. |
| `Product`      | A name and at most one group. Names of products, and of groups, are unique whatever the case of their letters.   |
| `Spelling`     | One text at one shop and what it is: a product, or not a product. It also remembers whether a product or group was added with it. |
| `ItemMatch`    | An item's answer: the product or none, the spelling it follows, and its `MatchOrigin` (`KnownSpelling`, `Answer`, `ByHand` or `Searches`). An item without one is unsorted. |
| `PutOffText`   | A text at a shop that a member chose Not now for, and when.                                                      |

- **The same text.** `SpellingText.Of` decides which texts are the same: it takes out every size, joins repeated spaces and ignores case. When no letter or digit would be left, the whole text counts. `TOM PRSV 450G` and `Tom  Prsv 1KG` are the same.
- **The same shop** is the same `ShopKey`. Purchases without a shop count as one shop.
- **An answer** (`ItemSorting.AnswerAsync`) adds the spelling and matches every unsorted item with that text at that shop, and those that the searches matched. An item without a text is never asked about.
- **Not a product** is for lines such as a carrier bag or a discount. The item stays on the receipt, and that text isn't asked about again at that shop.
- **Undo** removes the spelling and unsorts everything that follows it. The product and the group that were added with the answer go too, unless something else uses them.
- **Not now** puts every item with that text at that shop behind the others, for the whole household.
- **Two answers at once.** One spelling can be kept for a text at a shop, so the first answer counts and the second member is told what it was sorted as.

`ItemMatchingWorker` matches unsorted items whose text is known already, and then those the [searches agree on](#matching-by-the-searches). It runs in the background when Menlo starts, after a receipt is saved, and after an answer or a correction, so saving never waits for it. When it fails it logs an error and tries again after a minute.

### Likely products

`IProductSearch.FindAsync(text)` gives the products a text is likely to be: at most ten, each once, the best first, with a score from 0 to 1. A product that is nothing like the text isn't among them. Two searches answer it together. `SpellingSearch` looks at the letters, with the `similarity` of PostgreSQL's `pg_trgm`, which counts the groups of three letters that two texts share.

`MeaningSearch` compares what the text means, with vectors from an embedding model.

- **The order** is by 0.7 × meaning + 0.3 × spelling. While there is no embedding model, or the text or a product has no vector, the spelling alone decides.
- **The score of a product** in each search is that of its best spelling at any shop, or of its name when that is better.
- **The text that is compared** is `ComparedText.Of`: the text without its size, and without the shop's prefix when it starts with one, such as `PNP` or `CHK`. The prefix stays when nothing else would be left. Capitals don't count. `CHK TOMATO PRESRV 1KG` is compared as `TOMATO PRESRV`.
- **A spelling keeps its compared text**, so it can be indexed. A change to the list of prefixes needs a migration that works out the stored ones again.
- **A text that isn't a product** is never among the likely products.

They are worked out when an item is opened, and the page never waits for the model.

### Matching by the searches

The worker matches an unsorted item by itself when both searches put the same product first and its spelling score is at least `Menlo:Purchases:MinSpellingScore` (`SearchRule`). Two products that tie for first place are neither of them first. Anything else stays unsorted for a member.

- **Its `MatchOrigin` is `Searches`**, and the product page and the receipt page say "Matched by Menlo" at the item.
- **It teaches no spelling**, so a mistake isn't remembered.
- **Texts the model sees** are `ComparedText` in small letters (`EmbeddedText`): `task: search result | query: tomato presrv` for an item, and `title: none | text: tomato jam` for a name or a spelling.
- **Vectors are kept** in `text_vectors` with their text and model, so a text goes to the model once. The worker asks for the missing ones, 32 at a time, and removes the ones nothing uses. They are compared in memory.
- **`MatchingRun`** remembers the model, the limit and `SearchRule.Version` that the items were matched with. When one of them changes, the worker looks again at the unsorted items and at those with the origin `Searches`, and at nothing else. Raise `SearchRule.Version` with any change to the rule or to the texts the model sees.
- **When the model is away** or fails, it logs a warning and tries again after five minutes, or when there is something new. Saving, sorting and the search by spelling go on.
- **An answer given meanwhile counts.** The searches only take items that are still unsorted when they save.

| Setting                            | Default | Rule                                                                          |
| ---------------------------------- | ------- | ----------------------------------------------------------------------------- |
| `Menlo:AI:EmbeddingModel`          | none    | The model. When blank, the searches match nothing, and what they matched stays |
| `Menlo:Purchases:MinSpellingScore` | `0.5`   | From 0 to 1. The lowest spelling score that an item is matched with           |

The deployment guide says how to [switch it on in production](../../deployment/README.md#matching-purchased-items-by-meaning).

### The order

`UnsortedItem.ListOf` lists each text at a shop once, with its newest item. The newest purchase comes first, and within a purchase the order is the receipt's. What was put off comes after everything else, the one that was put off longest ago first.

## Correcting products

`ProductCorrections` changes products, spellings and matches, and `ProductGroups` changes groups. A correction doesn't change the purchase.

| Correction                | Does                                                                                                      |
| ------------------------- | --------------------------------------------------------------------------------------------------------- |
| Rename a product          | Gives it another name. A name that another product has is refused, with a link to join the two.           |
| Change a product's group  | Puts it in another group.                                                                                 |
| Join a product            | Moves its items and spellings to the other product, which keeps its name and group. The joined one is deleted. |
| Move a spelling           | Links it to another product. The items that follow it go along, and so do items bought later. Items that were moved by hand stay. |
| Move an item              | Moves that item alone, to another product or to not a product. Its `MatchOrigin` becomes `ByHand`. For an item that the searches matched, "Use this for every PNP TOM PRSV at Pick n Pay" makes it an answer instead: Menlo remembers the text, and every item with it at that shop that is unsorted or was matched by the searches goes along. |
| Rename a group            | Gives it another name. A name that another group has is refused, with a link to join the two.             |
| Join a group              | Moves its products to the other group, which keeps its name. The joined one is deleted.                   |

- A join can't be undone, so the form asks to confirm and says what happens: "12 items and 3 texts go to Paper napkins. Serviettes disappears." Joining a product or a group with itself is refused.
- After a spelling moved, or its product or group was joined, Undo of the answer that made it leaves the product and the group in place.
- When someone else changes the same product at that moment, the correction is tried again on what is saved by then. A product, spelling, item or group that is gone gets a toast, and nothing is saved.

Claude adds groups with the connector's [`add_product_groups`](mcp-api.md#product-groups).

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

Under the title a line says how much of the month was left to the household: "This month you sorted 40 of 200 items". The second number is the items of purchases dated this month in South Africa, and the first is those that a member answered or moved by hand, rather than Menlo from a spelling it knew or by its searches. A month without items has no line.

Under the items to sort is a search, and the groups as tiles with their number of products. The groups with products come first, then "No group yet" when there are products without a group, then the empty groups. A tile lists the products of the group by name. The search finds products by a part of their name or of a spelling, and shows the text it found.

The state is in the address: `?item={itemId}` opens an item, and `&as=search` or `&as=new` opens a step of it. `?q=` searches and `?group=` lists a group, by its ID or `none`. The items to sort and what is listed under them are swapped on their own, and each keeps the other's part of the address. An item that isn't unsorted any more opens the first one. An item's ID is its purchase's ID and its position, `{purchaseId}-{position}`.

Home has one task for all unsorted items together, such as "8 items to sort" (see [Home's tasks](app-shell.md#homes-tasks)).

## The page of a product

`/purchases/products/{id}` shows a product's name, its group, how often it was bought and every time it was, newest first and ten at a time: the date, the shop, the text, the size and what was paid, with the full price when there was a discount. An item that was returned says so, and doesn't count as bought. **See receipt** opens the receipt page with the item marked. The spellings are under the items, each with its shop and how many items follow it.

A member who can edit the budget has **Rename**, **Change group** and **Join with another**, **Move this item** on each item and **Move** on each spelling. They open a panel, and the page behind it changes when it is saved. After a join, the page of the product that stays opens.

## Product groups

`/purchases/groups` lists the groups with their number of products. A member who can edit the budget adds, renames and joins them there. **Manage groups** on the Purchases page opens it.

## Using it from another feature

`IPurchases` is the contract other features use:

- `Record(NewPurchase)` adds a purchase to the current unit of work. It is saved with the caller's `SaveChangesAsync`, so the payment and its purchase are saved together. It refuses a purchase without items (`PurchaseWithoutItemsError`) and an item with neither a text nor a price (`EmptyPurchasedItemError`).
- `OfPaymentAsync(paymentId)` reads a payment's purchase with its items, or `null`.
- `CountItemsAsync(paymentIds)` answers the purchase, its number of items and its difference for each payment that has one.
- `AnswersOfAsync(purchaseId)` answers what each sorted item of a purchase is, by its position: a product with its name, or not a product, and its `MatchOrigin`. An unsorted item isn't in it.

## Endpoints

All return `404` while `Features:Budget` is off. Reading needs a member who can view the budget (`CanViewBudget`), and the `POST`s one who can edit it (`CanEditBudget`).

| Endpoint                                              | Does                                                                                  |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------- |
| `GET /api/budgets/{year}/payments/{paymentId}/purchase` | Gets the purchase: `id`, `paymentId`, `source`, `shop`, `date`, `isRefund`, `total`, `items` (each `position`, `text`, `size`, `price`, `lineId`, `discount`, `paid` and `matchOrigin`, which is `null` when it is unsorted), `discounts` (each `text` and `amount`), `fullPrice`, `discountOnItems`, `discountOnWhole` and `difference`. `404` when the year has no such payment, or the payment's items aren't known. |
| `GET /purchases?item=&as=&q=&group=`                  | The Purchases page, with the likely products of the open item. With `HX-Target: purchases-found`, only what is listed under the items to sort. |
| `GET /purchases/products/search?q=&except=`           | The products with that in their name, as a fragment, without the one with the ID in `except`. |
| `POST /purchases/items/{itemId}/answer`               | Saves an answer: `product` (an ID), or `name` with `group` (an ID) or `new-group`, or `answer=not-a-product`. `422` with the form when a name can't be used. |
| `POST /purchases/items/{itemId}/answer/undo`          | Takes the answer with the ID in `spelling` back.                                      |
| `POST /purchases/items/{itemId}/not-now`              | Puts the item behind the others.                                                      |
| `GET /purchases/receipts/{purchaseId}?view=&item=`    | The receipt page, with an item marked.                                                |
| `GET /purchases/products/{id}?page=&view=`            | The page of a product.                                                                |
| `POST /purchases/products/{id}/name`                  | Renames a product: `name`. `422` with the form when the name can't be used.           |
| `POST /purchases/products/{id}/group`                 | Changes its group: `group` (an ID).                                                   |
| `POST /purchases/products/{id}/join`                  | Joins it with the one that stays: `product` (an ID).                                  |
| `POST /purchases/spellings/{id}/move`                 | Moves a spelling: `product` (an ID).                                                  |
| `POST /purchases/items/{itemId}/move`                 | Moves one item: `product` (an ID), or `answer=not-a-product`. With `for-every`, for every item with the same text at that shop. |
| `GET /purchases/groups`                               | The page of the groups.                                                               |
| `POST /purchases/groups`                              | Adds a group: `name`. `422` with the form when the name can't be used.                |
| `POST /purchases/groups/{id}/name`                    | Renames a group: `name`.                                                              |
| `POST /purchases/groups/{id}/join`                    | Joins it with the one that stays: `group` (an ID).                                    |

A `GET` on the address of a correction answers its form. It needs `CanEditBudget` as well.

The [payment lists](../explanations/budget-domain.md) answer `purchase` on each payment: its `id`, the number of `items` and the `difference`, or `null`.

## The receipt page

The page shows the shop, the date, each item with its product, text, size and price, and the total. An item without a product says "Not sorted" or "Not a product". An item that the searches matched says "Matched by Menlo", and a member who can edit the budget can move it there with **Move this item**. An item without a price says "Price not read", and one without a text says "Text not read". An item with a discount shows its full price, the discount and what was paid under its text. On a refund each item has the badge "Returned" and the total is "Total paid back".

When there are discounts, or the receipt doesn't add up, "Items at full price", "Discounts on items" and "Discount on the whole receipt" come before the total. A kind of discount the receipt doesn't have is left out.

A receipt that doesn't add up says so above its items: "Doesn't add up. The items come to R 20.00 more than was paid." The link on the payment's row then has a warning mark with the same text as its label.

`view` is the path Close goes back to. The link on a payment's row sends the budget page with that payment's row as the fragment, so Close lands on the payment. Anything that isn't a path within Menlo is dropped, and Close then goes to the budget.

`item` marks one item with "Your item" and brings it into view. Close then goes back to where it was opened: that item on the Purchases page, or the page of its product.

## Storage

Purchases are in `purchases.purchases` and their items in `purchases.purchased_items`, keyed by purchase and position. The discounts on the whole receipt are JSONB on the purchase. Products, their groups, the spellings, the matches, the put-off texts, the vectors of the texts and the last matching run are in the same schema. A vector is a `bytea` of 4-byte numbers. The database deletes a purchase, its items and their matches with the payment (`ON DELETE CASCADE`), however the payment goes. When a budget line is removed, the items that landed on it land on none (`ON DELETE SET NULL`).

The search for likely products has a GiST index with `gist_trgm_ops` on `products.name` and one on `spellings.compared_text`, which give the closest texts first.

Searching a part of a product's name or of a spelling uses trigram indexes (`ix_products_name_trigrams` on `lower(name)` and `ix_spellings_text_trigrams`).

Both kinds of index need PostgreSQL's `pg_trgm` extension, which the migrations add.
