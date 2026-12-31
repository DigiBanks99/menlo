using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using System.Globalization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// An item as it was typed, its place in the reading, or an empty text for an added one, and what the member said it is.
/// </summary>
public sealed record ReceiptItemInput(string ReadAs, string Text, string Price, string Discount, ReceiptItemAnswerRequest? Answer = null)
{
    /// <summary>An item to fill in.</summary>
    public static ReceiptItemInput Blank { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);
}

/// <summary>A discount on the whole receipt as it was typed, with what the receipt calls it.</summary>
public sealed record ReceiptDiscountInput(string Text, string Amount);

/// <summary>What was removed last, and where it was, so it can be put back. It is an item or a discount.</summary>
public sealed record RemovedReceiptRow(int Index, ReceiptItemInput? Item, ReceiptDiscountInput? Discount);

/// <summary>
/// The items and discounts as the form has them. Every value is the text the member typed, so the list comes back as it was
/// typed. A row that was just added or put back takes the focus, and so does the product of an item that was just chosen.
/// </summary>
public sealed partial record ReceiptItemsInput(
    IReadOnlyList<ReceiptItemInput> Items,
    IReadOnlyList<ReceiptDiscountInput> Discounts,
    IReadOnlyList<ReceiptLineDto> Read,
    RemovedReceiptRow? Removed = null,
    bool WasRefused = false,
    int? ItemInFocus = null,
    int? DiscountInFocus = null,
    ReceiptItemChoosing? Choosing = null,
    int? ProductInFocus = null)
{
    /// <summary>The names of the list's fields.</summary>
    public const string ListField = "items", ReadAsField = "item-read-as", TextField = "item-text", PriceField = "item-price",
        DiscountField = "item-discount", WholeTextField = "discount-text", WholeAmountField = "discount-amount",
        RemovedIndexField = "removed-index", RemovedKindField = "removed-kind", RemovedReadAsField = "removed-read-as",
        RemovedTextField = "removed-text", RemovedPriceField = "removed-price", RemovedDiscountField = "removed-discount";

    /// <summary>What can change in the list. Typing over a field is <see cref="Typed"/>.</summary>
    public const string Typed = "item", AddItem = "items-add", AddDiscount = "items-add-discount", RemoveItem = "items-remove-",
        RemoveDiscount = "items-remove-discount-", Undo = "items-undo";

    /// <summary>What the list field holds when a field in the list was refused.</summary>
    public const string Refused = "refused";

    private const string ItemKind = "item", DiscountKind = "discount";

    /// <summary>The items as they were read.</summary>
    public static ReceiptItemsInput Of(ReceiptReadingDto? reading)
    {
        IReadOnlyList<ReceiptLineDto> read = reading?.Lines ?? [];

        return new(
            [
                .. read
                    .Select((line, index) => new ReceiptItemInput(
                        (index + 1).ToString(CultureInfo.InvariantCulture), line.Description ?? string.Empty, Text(line.Amount?.Amount), Text(line.Discount?.Amount)))
                    .Where(item => item.Text.Trim().Length > 0 || item.Price.Length > 0)
            ],
            [.. (reading?.Discounts ?? []).Select(discount => new ReceiptDiscountInput(discount.Text ?? string.Empty, Text(discount.Amount.Amount)))],
            read);
    }

    /// <summary>The items as they come back from the browser, or as they were read when the form has no list.</summary>
    public static ReceiptItemsInput From(IFormCollection form, ReceiptReadingDto? reading)
    {
        if (!form.ContainsKey(ListField))
        {
            return Of(reading);
        }

        string[] texts = Values(TextField);
        string[] places = Values(ReadAsField);
        string[] prices = Values(PriceField);
        string[] discounts = Values(DiscountField);
        string[] names = Values(WholeTextField);
        string[] answers = Values(AnswerField);

        return new(
            [.. texts.Select((text, index) => new ReceiptItemInput(At(places, index), text, At(prices, index), At(discounts, index), AnswerIn(At(answers, index))))],
            [.. Values(WholeAmountField).Select((amount, index) => new ReceiptDiscountInput(At(names, index), amount))],
            reading?.Lines ?? [],
            RemovedIn(form),
            form[ListField] == Refused,
            Choosing: ReceiptItemChoosing.In(form, texts.Length));

        string[] Values(string field) => [.. form[field].Select(value => value ?? string.Empty)];
    }

    /// <summary>Applies the change the member made to the list. What was removed before can't be put back any more.</summary>
    public ReceiptItemsInput Apply(string changed)
    {
        ReceiptItemsInput next = this with { Removed = null };

        return changed switch
        {
            AddItem when Items.Count < CheckedItems.MaxItems => next with { Items = [.. Items, ReceiptItemInput.Blank], ItemInFocus = Items.Count },
            AddDiscount when Discounts.Count < CheckedItems.MaxItems => next with
            {
                Discounts = [.. Discounts, new(string.Empty, string.Empty)],
                DiscountInFocus = Discounts.Count
            },
            Undo when Removed is { Item: { } item, Index: var index } => next with { Items = Inserted(Items, index, item), ItemInFocus = index, Choosing = null },
            Undo when Removed is { Discount: { } discount, Index: var index } => next with { Discounts = Inserted(Discounts, index, discount), DiscountInFocus = index },
            _ when IndexIn(changed, RemoveDiscount, Discounts.Count) is { } index => next with
            {
                Discounts = [.. Discounts.Where((_, at) => at != index)],
                Removed = new(index, null, Discounts[index])
            },
            _ when IndexIn(changed, RemoveItem, Items.Count) is { } index => next with
            {
                Items = [.. Items.Where((_, at) => at != index)],
                Choosing = null,
                Removed = new(index, Items[index], null)
            },
            _ => next.Chosen(changed)
        };
    }

    /// <summary>Whether a change adds, removes or puts back a row, so the whole list has to be drawn again.</summary>
    public static bool ChangesRows(string changed) => changed.StartsWith("items-", StringComparison.Ordinal);

    /// <summary>The items and discounts to check or save. A price or discount that isn't an amount counts as none.</summary>
    public ReceiptItemsRequest Request => new(
        [
            .. Items.Select(item => new ReceiptItemRequest(
                TooLong(item) ? item.Text[..CheckedItems.MaxTextLength] : item.Text,
                Amount(item.Price, ReadLine(item)?.Amount),
                Amount(item.Discount, ReadLine(item)?.Discount),
                Place(item),
                item.Answer))
        ],
        [
            .. Discounts
                .Select(discount => (discount.Text, Amount: Amount(discount.Amount, null)))
                .Where(discount => discount.Amount is not null)
                .Select(discount => new ReceiptDiscountRequest(discount.Text.Length == 0 ? null : discount.Text, discount.Amount!.Value))
        ]);

    /// <summary>What is wrong with the list, for each field by its name and place: <c>item-price-0</c>.</summary>
    public FormErrors Errors
    {
        get
        {
            FormErrors errors = FormErrors.None;
            for (int index = 0; index < Items.Count; index++)
            {
                ReceiptItemInput item = Items[index];
                if (TooLong(item))
                {
                    errors.Add($"{TextField}-{index}", $"Use at most {CheckedItems.MaxTextLength} characters.");
                }

                if (item.Price.Trim().Length > 0 && Amount(item.Price, ReadLine(item)?.Amount) is null)
                {
                    errors.Add($"{PriceField}-{index}", "Enter the price, such as 24.99.");
                }

                if (item.Discount.Trim().Length > 0 && Amount(item.Discount, ReadLine(item)?.Discount) is null)
                {
                    errors.Add($"{DiscountField}-{index}", "Enter the discount, such as 5.00.");
                }
            }

            for (int index = 0; index < Discounts.Count; index++)
            {
                if (Discounts[index].Amount.Trim().Length > 0 && Amount(Discounts[index].Amount, null) is null)
                {
                    errors.Add($"{WholeAmountField}-{index}", "Enter the discount, such as 5.00.");
                }
            }

            if (Choosing?.New is { Errors.IsValid: false })
            {
                errors.Add(ChoosingField, "The new product can't be used yet.");
            }

            return errors;
        }
    }

    // What was read is taken as it is, whatever it is, for as long as it isn't typed over
    private static decimal? Amount(string text, ReceiptMoneyDto? read) =>
        read is not null && text == Text(read.Amount)
            ? read.Amount
            : BudgetPaymentFormModel.TryAmount(text, out decimal amount) && Money.IsStorable(amount) ? amount : null;

    private bool TooLong(ReceiptItemInput item) => item.Text.Length > CheckedItems.MaxTextLength && item.Text != ReadLine(item)?.Description;

    private static int? Place(ReceiptItemInput item) =>
        int.TryParse(item.ReadAs, NumberStyles.None, CultureInfo.InvariantCulture, out int place) ? place : null;

    private ReceiptLineDto? ReadLine(ReceiptItemInput item) => Place(item) is { } place && place >= 1 && place <= Read.Count ? Read[place - 1] : null;

    private static string Text(decimal? amount) => amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string At(string[] values, int index) => index < values.Length ? values[index] : string.Empty;

    private static IReadOnlyList<T> Inserted<T>(IReadOnlyList<T> rows, int index, T row)
    {
        List<T> all = [.. rows];
        all.Insert(Math.Clamp(index, 0, all.Count), row);
        return all;
    }

    private static int? IndexIn(string changed, string prefix, int count) =>
        changed.StartsWith(prefix, StringComparison.Ordinal)
        && int.TryParse(changed.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
        && index < count
            ? index
            : null;

    private static RemovedReceiptRow? RemovedIn(IFormCollection form)
    {
        if (!int.TryParse(form[RemovedIndexField], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            return null;
        }

        return form[RemovedKindField] == DiscountKind
            ? new(index, null, new(form[RemovedTextField].ToString(), form[RemovedDiscountField].ToString()))
            : new(index, new(form[RemovedReadAsField].ToString(), form[RemovedTextField].ToString(), form[RemovedPriceField].ToString(), form[RemovedDiscountField].ToString(), AnswerIn(form[RemovedAnswerField].ToString())), null);
    }

    /// <summary>The fields that carry what was removed, so Undo can put it back.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> FieldsOf(RemovedReceiptRow removed) =>
    [
        new(RemovedIndexField, removed.Index.ToString(CultureInfo.InvariantCulture)),
        new(RemovedKindField, removed.Item is null ? DiscountKind : ItemKind),
        new(RemovedReadAsField, removed.Item?.ReadAs ?? string.Empty),
        new(RemovedTextField, removed.Item?.Text ?? removed.Discount?.Text ?? string.Empty),
        new(RemovedPriceField, removed.Item?.Price ?? string.Empty),
        new(RemovedDiscountField, removed.Item?.Discount ?? removed.Discount?.Amount ?? string.Empty),
        new(RemovedAnswerField, TextOf(removed.Item?.Answer))
    ];
}

/// <summary>An item's row: its fields, each with an ID, a name that says which item it is of, and what is wrong with it.</summary>
/// <param name="ReadAs">Its place in the reading, or empty.</param>
/// <param name="Name">"item 3", for the fields' labels.</param>
/// <param name="Text">The text.</param>
/// <param name="Price">The full price.</param>
/// <param name="Discount">The discount on the item, or null for an item without one.</param>
/// <param name="Remove">The change that removes it.</param>
/// <param name="Product">What it is, or null for a member who can't say so.</param>
public sealed record ReceiptItemRow(
    string ReadAs,
    string Name,
    ReceiptItemField Text,
    ReceiptItemField Price,
    ReceiptItemField? Discount,
    string Remove,
    ReceiptItemProduct? Product);

/// <summary>The row of a discount on the whole receipt.</summary>
/// <param name="Text">What the receipt calls it, or empty.</param>
/// <param name="Label">What the row says.</param>
/// <param name="Name">"discount 1 on the whole receipt", for the field's label.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Remove">The change that removes it.</param>
public sealed record ReceiptDiscountRow(string Text, string Label, string Name, ReceiptItemField Amount, string Remove);

/// <summary>A field of a row.</summary>
/// <param name="Id">The control's ID.</param>
/// <param name="Value">What was typed.</param>
/// <param name="Error">What is wrong with it, or null.</param>
/// <param name="TakesFocus">Whether the focus goes to it, because its row was just added or put back.</param>
public sealed record ReceiptItemField(string Id, string Value, string? Error, bool TakesFocus = false);

/// <summary>What was removed, and the fields that put it back.</summary>
public sealed record ReceiptItemsUndoModel(string Message, IReadOnlyList<KeyValuePair<string, string>> Fields, string RefreshUrl);

/// <summary>The list of a receipt's items on the check page.</summary>
/// <param name="Summary">"6 items", and by how much they don't add up.</param>
/// <param name="Open">Whether the list starts open.</param>
/// <param name="Items">The items.</param>
/// <param name="Discounts">The discounts on the whole receipt.</param>
/// <param name="CanAddItem">Whether another item can be added.</param>
/// <param name="CanAddDiscount">Whether another discount can be added.</param>
/// <param name="Undo">What was removed by the last change, or null.</param>
/// <param name="Request">The items and discounts to save.</param>
/// <param name="Errors">What is wrong with the list.</param>
/// <param name="IsRedrawn">Whether the change needs the whole list to be drawn again.</param>
/// <param name="RefreshUrl">Where a change is sent.</param>
public sealed record ReceiptItemsModel(
    string Summary,
    bool Open,
    IReadOnlyList<ReceiptItemRow> Items,
    IReadOnlyList<ReceiptDiscountRow> Discounts,
    bool CanAddItem,
    bool CanAddDiscount,
    ReceiptItemsUndoModel? Undo,
    ReceiptItemsRequest Request,
    FormErrors Errors,
    bool IsRedrawn,
    string RefreshUrl)
{
    /// <summary>The IDs of the list and of the parts that are sent alone.</summary>
    public const string Id = "receipt-items", SummaryId = "receipt-items-summary", UndoId = "receipt-items-undo";

    /// <summary>What the hidden list field says: whether a field in the list was refused.</summary>
    public string State => Errors.IsValid ? "checked" : ReceiptItemsInput.Refused;

    /// <summary>The list after a change, or as it was read when nothing changed.</summary>
    /// <param name="input">The items as they were typed.</param>
    /// <param name="difference">How much more they come to than was paid, or null when there is no total.</param>
    /// <param name="kind">The payment's kind.</param>
    /// <param name="refreshUrl">Where a change is sent.</param>
    /// <param name="changed">What was changed, or empty.</param>
    /// <param name="products">The products to choose from, or null for a member who can't choose one.</param>
    public static ReceiptItemsModel Of(
        ReceiptItemsInput input,
        decimal? difference,
        PaymentKind kind,
        string refreshUrl,
        string changed,
        ReceiptItemProducts? products = null)
    {
        FormErrors errors = input.Errors;
        products?.Refuse(input, errors);
        int count = input.Items.Count(item => item.Text.Trim().Length > 0 || item.Price.Trim().Length > 0);
        decimal off = count == 0 ? 0m : difference ?? 0m;
        bool changesRows = ReceiptItemsInput.ChangesRows(changed);

        return new(
            ReceiptsPresentation.ItemsSummary(count, off, kind == PaymentKind.Refund),
            off != 0m || changesRows || !errors.IsValid,
            [.. input.Items.Select((item, index) => Row(item, index, index == input.ItemInFocus))],
            [.. input.Discounts.Select((discount, index) => DiscountRow(discount, index, index == input.DiscountInFocus))],
            input.Items.Count < CheckedItems.MaxItems,
            input.Discounts.Count < CheckedItems.MaxItems,
            input.Removed is { } removed ? new(RemovedMessage(removed), ReceiptItemsInput.FieldsOf(removed), refreshUrl) : null,
            input.Request,
            errors,
            changesRows || input.WasRefused || !errors.IsValid || (changed == "amount" && off != 0m),
            refreshUrl);

        ReceiptItemRow Row(ReceiptItemInput item, int index, bool takesFocus)
        {
            string number = (index + 1).ToString(CultureInfo.InvariantCulture);

            return new(
                item.ReadAs,
                $"item {number}",
                Field(ReceiptItemsInput.TextField, index, item.Text, takesFocus),
                Field(ReceiptItemsInput.PriceField, index, item.Price),
                item.Discount.Length == 0 ? null : Field(ReceiptItemsInput.DiscountField, index, item.Discount),
                $"{ReceiptItemsInput.RemoveItem}{index.ToString(CultureInfo.InvariantCulture)}",
                products?.Of(input, index, errors));
        }

        ReceiptDiscountRow DiscountRow(ReceiptDiscountInput discount, int index, bool takesFocus) => new(
            discount.Text,
            discount.Text.Length == 0 ? "Discount on the whole receipt" : $"Discount on the whole receipt: {discount.Text}",
            $"discount {(index + 1).ToString(CultureInfo.InvariantCulture)} on the whole receipt",
            Field(ReceiptItemsInput.WholeAmountField, index, discount.Amount, takesFocus),
            $"{ReceiptItemsInput.RemoveDiscount}{index.ToString(CultureInfo.InvariantCulture)}");

        ReceiptItemField Field(string name, int index, string value, bool takesFocus = false)
        {
            string id = $"{name}-{index.ToString(CultureInfo.InvariantCulture)}";

            return new(id, value, errors.For(id), takesFocus);
        }
    }

    /// <summary>The htmx attributes that send a change of the list with the whole form, and swap the form for the answer.</summary>
    public static Dictionary<string, object> Asks(string refreshUrl, string changed) => new()
    {
        ["form"] = BudgetPaymentReceipt.FormId,
        ["hx-post"] = refreshUrl,
        ["hx-include"] = $"#{BudgetPaymentReceipt.FormId}",
        ["hx-target"] = $"#{BudgetPaymentReceipt.FormId}",
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = $"#{BudgetPaymentReceipt.FormId}:replace",
        ["hx-vals"] = $$"""{"{{BudgetPaymentFormModel.Changed}}":"{{changed}}"}"""
    };

    /// <summary>The attributes of a field that is typed over.</summary>
    public Dictionary<string, object> Typed => new(Asks(RefreshUrl, ReceiptItemsInput.Typed)) { ["hx-trigger"] = "change" };

    private static string RemovedMessage(RemovedReceiptRow removed) =>
        removed.Item is not { } item ? "Discount removed." : item.Text.Trim().Length == 0 ? "Item removed." : $"{item.Text.Trim()} removed.";
}
