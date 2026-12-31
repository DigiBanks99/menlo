# Receipts API Reference

A receipt is 1 to 3 photos of a payment, such as a till slip, that the agent reads for a member to check (see the glossary). Receipts belong to a budget year, and the endpoints live under `/api/budgets/{year}/receipts`. The code is in `src/api/Menlo.Api/Receipts/`; the aggregate is `Menlo.Lib.Receipts.Entities.Receipt`.

## Common behaviour

- **Sign-in.** Every endpoint needs a signed-in user. Every member can do everything: there is no receipt policy.
- **Feature flag.** Every endpoint returns `404` while `Features:Budget` is off.
- **Anti-forgery.** `POST` and `DELETE` need the `X-XSRF-TOKEN` header (see [Anti-forgery](authentication-api.md#anti-forgery)).
- **Year.** A receipt is only found under its own year: asking for it under another year returns `404`.
- **Handlers.** The endpoints call `ReceiptHandlers`, which pages call too.

## Endpoints

| Endpoint                                         | Does                                                                                                     |
| ------------------------------------------------ | -------------------------------------------------------------------------------------------------------- |
| `POST /api/budgets/{year}/receipts`              | Sends a receipt. Returns `202` with the receipt, Waiting, and its URL in `Location`.                     |
| `GET /api/budgets/{year}/receipts`               | Lists the year's receipts, newest first: `id`, `year`, `status`, `takenBy`, `takenAt`, `photos`, `budgetView`. |
| `GET /api/budgets/{year}/receipts/{id}`          | Gets one receipt: the list's fields, plus `attempts` and `reading`, what was read (`null` until read).  |
| `GET /api/budgets/{year}/receipts/{id}/photos/{n}` | Gets photo `n`, counting from 1, as `image/jpeg`. `404` if there is no such photo.                     |
| `GET /api/budgets/{year}/receipts/{id}/check`    | Checks a receipt that has been read: the filled-in payment, the fields it couldn't read and the rule messages (see [Checking a receipt](#checking-a-receipt)). |
| `POST /api/budgets/{year}/receipts/{id}/payment` | Saves the checked payment, keeps the items as a purchase, and deletes the receipt and its photos. Returns `201` with the payment (see [Saving a receipt as a payment](#saving-a-receipt-as-a-payment)). |
| `DELETE /api/budgets/{year}/receipts/{id}`       | Discards the receipt, photos and all. Returns `204`.                                                     |
| `GET /api/receipts/events`                       | Streams receipt changes as server-sent events (see [The events stream](#the-events-stream)).             |

`status` is `Waiting`, `Reading`, `ReadyToCheck` or `CouldntRead`. `reading` has `total`, `date`, `merchant`, `isRefund`, `lines` (each a `description`, an `amount`, the full price, and a `discount`), `unreadLines`, `sawMoreThanOneTotal`, `proposedSplits` (the items grouped onto budget lines or left unsorted, at what was paid for them), `discounts` (the ones on the whole receipt, each a `text` and an `amount`) and `difference`; any of them may be empty. Amounts are `{ amount, currency }`. `difference` is a number in rands: the full prices, less all discounts, less the total.

## Checking a receipt

`GET /api/budgets/{year}/receipts/{id}/check` works from what was read, with no model call (`ReceiptCheck.Of` in `Menlo.Lib.Receipts.ValueObjects`, called by `ReceiptHandlers.CheckAsync`). It answers `200` for a receipt that is ReadyToCheck or CouldntRead, and:

- `404` when the year has no such receipt, with `code` `Receipt.NotFound`;
- `409` when the receipt is still Waiting or Reading, with `code` `Receipt.InvalidStatus`.

The body has these parts:

- **`payment`**, the form filled in, in the shape of the body that saves it: `kind` (`Refund` when the slip is a refund, otherwise `ExpensePayment`), `date`, `amount` (the total, in rands), `memberId` (who took the photos), `note` (the merchant) and `splits`, each with `lineId`, `categoryId`, `amount` and the read `items` in it. `date`, `amount` and `note` are `null` when they weren't read. A split with neither a line nor a category is unsorted and has to be placed before it can be saved. When the total was read and the items add up to less, the difference is added as an unsorted split with no items; when the total was read and no items were, the whole total is one unsorted split.
- **`couldntRead`**: the form fields the reading left empty, from `amount`, `date` and `note`. A receipt that couldn't be read gives an empty payment with all three.
- **`discounts`**, **`sharedDiscount`** and **`difference`**: the discounts on the whole receipt, how much of them was shared over the splits (`null` when nothing was), and how much more the items come to than the total (`null` without a total).
- **`messages`**: what the rules flag. None blocks saving. They are, in this order:

| Rule                                         | Message                                                                                        |
| -------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| More than one total seen                     | `This photo may hold more than one slip`                                                       |
| The items don't add up to the total          | `The items add up to R395, the slip says R420`                                                 |
| The date is over a month from the photo      | `The date, 3 March 2026, is more than a month from the day the photo was taken`                |
| Items not sorted                             | `R45 not sorted`, the sum of the unsorted splits, the difference included                      |

The month is counted from the day the photo was taken by Africa/Johannesburg time. Rand is written without cents when whole, as the budget's judgements write it.

### Sharing a discount

A discount on one item is already taken off its split. The discounts on the whole receipt are shared over the proposed splits before the rules above look at them (`ReceiptDiscount.Share`), so they apply to what is left:

- each split's share is its amount ÷ the sum of all splits × the discounts, rounded down to the cent;
- the cents left over go to the largest split, or to the first of the largest;
- discounts larger than the splits together aren't shared;
- a split that comes to R0 is left out, because a payment can't have one.

| | Groceries | Household | Total |
| --- | --- | --- | --- |
| Items after their own discounts | R200.00 | R62.95 | R262.95 |
| Share of R15.00 | R11.41 | R3.59 | R15.00 |
| Split | R188.59 | R59.36 | R247.95 |

### Correcting the items

`CheckedItems` in `Menlo.Lib.Receipts.ValueObjects` holds the items and discounts as a member left them, each item with its place in the reading, or none for an added one. The proposed splits, the shared discount, the messages and the purchase are all worked out from it, with the payment's amount as the total. Without corrections it is what was read. No model is asked.

- A corrected item stays in the split the agent proposed for it. An added item is unsorted. A split without items goes.
- A receipt can have 200 items and 200 discounts, a text 200 characters, and prices and discounts start at R0.00. What was read and not changed is always taken.
- An item with neither a text nor a price is left out.

### What an item is

A checked item can carry a member's answer: a product Menlo has, a new product with its group, or not a product (`GivenAnswer`). It goes with the item, whatever is corrected afterwards. Nothing is made until the receipt is saved, so a receipt that is discarded, or a payment that is refused, leaves no product, group or spelling behind. Then it counts as an [answer given while sorting](purchases.md#sorting-items-into-products), for the text as it was corrected.

## Saving a receipt as a payment

`POST /api/budgets/{year}/receipts/{id}/payment` takes the payment as the member checked it, in the body of `POST /api/budgets/{year}/payments` (`RecordPaymentRequest`: `kind`, `date`, `amount`, `memberId`, `note`, `splits` of `lineId`, `categoryId` and `amount`, and `saveAnyway`), and records it through `PaymentHandlers.RecordAsync`, the handler a typed payment uses, so it follows every rule of a typed payment, the duplicate warning included. The line isn't matched from the note: that match only fills in the form of a typed payment. The body may also have what was bought, as the member checked it:

- `items`, each with a `text`, `price`, `discount` and `readAs`, its place in the reading's `lines` from 1, or `null` for an added item, and an `answer` or `null`. An `answer` is one of `{ productId }`, `{ name, groupId }` or `{ name, newGroup }` for a new product, whose group may be left out, and `{ notAProduct: true }`;
- `discounts` on the whole receipt, each with a `text` and an `amount`.

Either may be left out, and then what was read counts. The items are kept as a [purchase](purchases.md). The payment, the purchase and the deletion of the receipt, photos and all, are saved together.

- `201` with the payment and its URL in `Location`; the receipt and its photos are gone. When there are no items, there is no purchase.
- `400` and `409` as for recording a payment (a possible duplicate is a `409` with the matching payment, unless `saveAnyway` is set). The receipt stays, and there is no purchase. Items that break a limit, and an `answer` that isn't one of the forms above, are a `400` with `code` `Receipt.InvalidItems`. So is an answer with a product or group that is gone (`Product.Gone`) or a name that can't be used (`Product.InvalidName`, `ProductGroup.InvalidName`).
- `403` when an item has an `answer` and the member can't edit the budget (`CanEditBudget`).
- `404` when the year has no such receipt; `409` with `code` `Receipt.InvalidStatus` when it is still Waiting or Reading.

## Sending a receipt

The request is `multipart/form-data`:

- one file field per photo, under any name (the page uses `photos`), in order;
- an optional `budgetView` field: the path of the budget view it was sent from, kept so closing the receipt can go back there. Anything that isn't a path within Menlo is dropped: it must start with a single `/` and hold no control characters, since a browser drops tabs and line breaks from a URL and `/<tab>/example.com` would become `//example.com`.

The body is read straight from the request with a `MultipartReader`, so photos never go to a temporary file. A request may be at most 64 MB. A file field left blank (empty file name) is ignored.

It returns `400` with a problem-details body, and keeps nothing, when:

- there is no photo, or more than 3 (`code` `Receipt.InvalidPhotoCount`);
- a file isn't an image Menlo takes (`Receipt.UnreadablePhoto`, naming the file);
- the request isn't `multipart/form-data`.

### What happens to each photo

1. **Sniffed.** Its first bytes must be a JPEG, PNG, WebP or HEIC (an ISO `ftyp` box with a HEIF brand such as `heic` or `mif1`). The file name and content type are never trusted.
2. **Decoded** by Magick.NET, only as the sniffed format. A photo over 100 megapixels is refused before decoding, and ImageMagick's own limits, set at startup, refuse any photo wider or taller than 16,384 pixels.
3. **Turned upright** from its EXIF orientation, because the model server ignores it.
4. **Scaled down** to at most 4 megapixels, keeping its shape. Smaller photos keep their size.
5. **Stripped** of its metadata, location included, and **stored as a JPEG** (quality 85).

## Statuses

`Receipt` enforces these moves, and the reading worker makes them. A receipt starts Waiting. Reading it moves it to Reading, then to ReadyToCheck when it read anything usable (a total, date, merchant or line) or CouldntRead when it didn't. If the model is down, or Menlo restarts mid-read, it goes back to Waiting and the read doesn't count. A read that runs out of time counts as an attempt: the first goes back to Waiting, the second ends in CouldntRead.

## The reading worker

`ReceiptReadingWorker` (`src/api/Menlo.Api/Receipts/`) is a hosted service. Reading is never part of the upload: a read takes minutes, and Cloudflare drops a request after 125 seconds.

- **Only while the budget is on.** It does nothing while `Features:Budget` is off, the same flag as the endpoints. It checks the flag on every pass, so it starts reading once the flag is on.
- **One receipt at a time, oldest first** (by `takenAt`). It looks for a Waiting receipt every `PollInterval` (5 seconds), and goes straight to the next one after a read.
- **On start** it puts every receipt left in Reading back to Waiting, without counting an attempt: Menlo is one process, so those were being read when it stopped.
- **Reading starts at the model gate.** The receipt moves to Reading once its call is through the model gate (see [AI Services](ai-services.md#the-model-gate)), so Reading never shows while it is really waiting behind another model call. The vision timeout starts at the same point.
- **The read** sends every photo, in order, as the pages of one slip in a single vision call (see [The receipt reader](ai-services.md#the-receipt-reader)).
- **Model down.** Any failure other than a timeout (the server unreachable, an error status) puts the receipt back to Waiting without counting, and the worker tries again after `RetryInterval` (1 minute).
- **Timeout.** A read past `Menlo:AI:VisionTimeout` goes back to Waiting the first time, and is tried again at once. The second time it ends in CouldntRead.
- **Nothing usable**, including a reply that isn't the JSON asked for, ends in CouldntRead with what was read (possibly empty) kept on the receipt.
- **Discarded mid-read.** A receipt a member discards while it is being read is let go.
- **Stopping.** While Menlo shuts down, a receipt being read goes back to Waiting.

| Key                                    | Default  | Meaning                                                     |
| -------------------------------------- | -------- | ----------------------------------------------------------- |
| `Menlo:Receipts:Reading:PollInterval`  | 5 s      | How long to wait before looking again when nothing is waiting |
| `Menlo:Receipts:Reading:RetryInterval` | 1 minute | How long to wait before trying again after the model is down |

## The events stream

`GET /api/receipts/events` keeps open pages up to date. It needs a signed-in user and `Features:Budget`, like the rest. It is `text/event-stream`, and the events are HTML fragments, rendered by the same components as the pages:

| Event      | Data                                                                                              |
| ---------- | ------------------------------------------------------------------------------------------------- |
| `receipts` | The inside of the receipts list: a row per receipt not yet saved or discarded (any year), newest first, or "No receipts waiting." |
| `receipt-count` | The count of those receipts as a badge holds it ("2" and, for screen readers, "receipts waiting to be checked"), or nothing when there are none. The All receipts page shows it. |
| `count`    | The same with the statements that still have rows to decide added, for the navigation and the side rail. |

It sends all three when it opens, so a reconnect after a dropped connection catches up, and again whenever a receipt is sent, changes status or is discarded, or a statement is uploaded, decided, discarded or given suggested lines (`ReceiptEvents`, in memory: Menlo is one process). A burst of changes sends one update. Between changes it sends a `: heartbeat` comment every 30 seconds (`Menlo:Receipts:Events:Heartbeat`), so Cloudflare doesn't drop an idle connection. The response is `Cache-Control: no-store, no-transform` with `X-Accel-Buffering: no`, and Menlo doesn't compress it.

## The pages

[Home](app-shell.md#homes-tasks) lists the receipts that are ready to check or couldn't be read (`ReceiptHandlers.ListToCheckAsync`, which never loads photos). The navigation's count also has the ones still being read.

The side rail's Payments section and the All receipts page (`/receipts`) call the same `ReceiptHandlers`. Their routes, under the UI and behind `Features:Budget`:

| Route                          | Does                                                                            |
| ------------------------------ | ------------------------------------------------------------------------------- |
| `GET /receipts?view=`          | The All receipts page. `view` is where Close goes back to.                      |
| `POST /receipts/{year}`        | Sends a receipt from the rail's form; answers with the form (422 on a refusal). |
| `DELETE /receipts/{year}/{id}` | Discards a receipt; answers with the list as it now is.                         |
| `GET /receipts/{year}/{id}`    | The check page of a receipt that is ReadyToCheck or CouldntRead (see below). A receipt that isn't in the year, or isn't read yet, goes back to `/receipts` with a toast. |
| `POST /receipts/{year}/{id}/refresh` | Takes the form, the items and which part `changed`. Answers with the payment form with the change applied (the kind, the amount, an item, its product, a split added or removed), and out of band the items list, or only its summary and what each item is. |
| `POST /receipts/{year}/{id}/products` | Takes the form and `q`. Answers with the products that have that in their name, those that are new on this receipt first. Needs `CanEditBudget`. |
| `POST /receipts/{year}/{id}/payment` | Saves the form through `ReceiptHandlers.SaveAsPaymentAsync`. Saved: a toast and a move to the receipts list while other receipts wait, otherwise to the budget view. A refusal (422) or a possible duplicate (422 with Save anyway) shows the form again. |
| `POST /receipts/{year}/{id}/discard` | Discards the receipt from its check page and goes where saving would. |

### The check page

Each ReadyToCheck or CouldntRead row in the receipts list (and in the rail) has a Check link to `/receipts/{year}/{id}`. The page shows the receipt's photos (`/api/budgets/{year}/receipts/{id}/photos/{n}`) and items beside the typed payment's form (`BudgetPaymentForm`), filled in from `ReceiptHandlers.CheckAsync`: the kind, date, amount, member (whoever took the photo), the merchant as the note, and the proposed splits. A split the agent couldn't place has no line or category, so its select is empty until the member picks one. The photos are `MnlPhotos`: side by side with the form from 64rem wide, and a tap shows one full screen.

- **Couldn't read** marks the amount, date or note the agent left empty, until the member fills the field in. A receipt that couldn't be read at all opens the same page with an empty form and a message above it, to type in from the photos or to discard.
- **Rule messages** from the check sit above the splits.
- **The items** are in a folded list under the photos (`ReceiptItems`), between the photos and the form on a phone. The list is open when the items don't add up, and its heading says by how much: "6 items, R 15.00 less than was paid". A member can type over each text, price and discount, add items and discounts on the whole receipt, and remove them, with Undo until the next change. The corrections are only in the form until it is saved.
- **What an item is** shows on a small button under its text: the product that was chosen or that its text is known as at this shop, or "What is it?". It opens the choices under the item, one item at a time: a search, **It's new** with a name and a group, and **Not a product**. **Clear choice** takes a choice away, and Close changes nothing. A new product or group is only in the form until the receipt is saved, and can be picked for other items too. A new product that was typed is also saved when the member saves the receipt without pressing **Use it**. A member who can't edit the budget doesn't see the buttons.
- **The splits follow the items and the amount** until the member changes a split: its amount, line or category, or by adding or removing one. From then on they stay as they are, and only the difference is shown. The form's `proposed-splits` field holds the splits as they were proposed, so the server can tell.
- **A price that isn't an amount** is refused at its field. Nothing else about the items stops saving.
- **A shared discount** is named above the splits when there are several: "The discount of R 15.00 is shared over the splits".
- **Close and Cancel** go back to the budget view the receipt was sent from (`BudgetView`), or the year's budget when it has none.
- **The note doesn't match a line** on this form: editing it never changes the splits.

## Storage

Receipts are in `financial.receipts`, with what was read as JSONB, and photos are `bytea` rows in `financial.receipt_photos`, keyed by receipt and position. Receipts are deleted, not soft-deleted, so their photos go with them (see [Persistence](persistence.md)). The items of a saved receipt are in the `purchases` schema (see [Purchases](purchases.md#storage)).
