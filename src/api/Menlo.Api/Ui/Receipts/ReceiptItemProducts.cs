using CSharpFunctionalExtensions;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Purchases;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Ui.Components;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// A new product as it was typed.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Group">The group that was picked: its ID, or <see cref="NewGroupPrefix"/> and the name of one that is new on this
/// receipt.</param>
/// <param name="NewGroup">The group that was typed.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record NewProductInput(string Name, string Group, string NewGroup, FormErrors Errors)
{
    /// <summary>What the value of a group that isn't saved yet starts with.</summary>
    public const string NewGroupPrefix = "new:";

    /// <summary>The fields for an item, with the new product it has already.</summary>
    public static NewProductInput Of(ReceiptItemAnswerRequest? answer) =>
        new(answer?.Name ?? string.Empty, answer?.GroupId?.ToString() ?? string.Empty, answer?.NewGroup ?? string.Empty, FormErrors.None);

    /// <summary>The answer it is, or the same with what is wrong with it.</summary>
    public Result<ReceiptItemAnswerRequest, NewProductInput> Read()
    {
        FormErrors errors = FormErrors.None;
        Result<Product, PurchaseError> product = Product.Create(Name, null);
        if (product.IsFailure)
        {
            errors.Add(NewProductFormModel.NameField, product.Error.Message);
        }

        string? newGroup = Group.StartsWith(NewGroupPrefix, StringComparison.Ordinal) ? Group[NewGroupPrefix.Length..] : null;
        if (NewGroup.Trim().Length > 0)
        {
            Result<ProductGroup, PurchaseError> group = ProductGroup.Create(NewGroup);
            if (Group.Length > 0)
            {
                errors.Add(NewProductFormModel.NewGroupField, "Pick a group or type a new one, not both.");
            }
            else if (group.IsFailure)
            {
                errors.Add(NewProductFormModel.NewGroupField, group.Error.Message);
            }
            else
            {
                newGroup = group.Value.Name;
            }
        }

        return errors.IsValid
            ? new ReceiptItemAnswerRequest(Name: product.Value.Name, GroupId: Guid.TryParse(Group, out Guid id) ? id : null, NewGroup: newGroup)
            : this with { Errors = errors };
    }
}

/// <summary>
/// The item whose product is being chosen.
/// </summary>
/// <param name="Index">Its place in the list, from 0.</param>
/// <param name="New">The new product that is being typed, or null while searching.</param>
/// <param name="Picked">What was picked from the search, or empty.</param>
public sealed record ReceiptItemChoosing(int Index, NewProductInput? New = null, string Picked = "")
{
    /// <summary>The one in a form with a number of items, or null when none is open.</summary>
    public static ReceiptItemChoosing? In(IFormCollection form, int items) =>
        int.TryParse(form[ReceiptItemsInput.ChoosingField], NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < items
            ? new(
                index,
                form.ContainsKey(NewProductFormModel.NameField)
                    ? new(
                        form[NewProductFormModel.NameField].ToString(),
                        form[NewProductFormModel.GroupField].ToString(),
                        form[NewProductFormModel.NewGroupField].ToString(),
                        FormErrors.None)
                    : null,
                form[PurchasesEndpoints.ProductField].ToString())
            : null;
}

/// <summary>What the member says the items are.</summary>
public sealed partial record ReceiptItemsInput
{
    /// <summary>The fields with an item's answer, as the JSON endpoint takes it, and with the item that is open.</summary>
    public const string AnswerField = "item-answer", RemovedAnswerField = "removed-answer", ChoosingField = "choosing";

    /// <summary>What can change about an item's product. All but the first are about the item that is open.</summary>
    public const string OpenProduct = "items-product-", PickProduct = "items-pick", NewProduct = "items-new", UseNewProduct = "items-use-new",
        NotAProduct = "items-not-a-product", NoAnswer = "items-no-answer", BackToSearch = "items-back", CloseProduct = "items-close";

    private const string SameAsItem = "item-";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    /// <summary>An answer as its field holds it. An item without one has an empty field.</summary>
    public static string TextOf(ReceiptItemAnswerRequest? answer) => answer is null ? string.Empty : JsonSerializer.Serialize(answer, Json);

    /// <summary>The items without what they are, for a member who can't say so.</summary>
    public ReceiptItemsInput WithoutAnswers() => this with { Items = [.. Items.Select(item => item with { Answer = null })], Choosing = null };

    /// <summary>Uses the new product that was typed when the receipt is saved without choosing it first.</summary>
    public ReceiptItemsInput WithTypedProduct() => Choosing?.New is { } typed && typed.Name.Trim().Length > 0 ? Chosen(UseNewProduct) : this;

    /// <summary>The products that aren't saved yet, to choose for another item than the one that is open.</summary>
    public IEnumerable<ProductResult> NewProducts => Items
        .Select((item, index) => (item.Answer?.Name, Index: index))
        .Where(item => item.Name is not null && item.Index != Choosing?.Index)
        .DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
        .Select(item => new ProductResult($"{SameAsItem}{item.Index.ToString(CultureInfo.InvariantCulture)}", item.Name!, "New on this receipt"));

    /// <summary>The groups that aren't saved yet.</summary>
    public IEnumerable<string> NewGroups => Items.Select(item => item.Answer?.NewGroup).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    private ReceiptItemsInput Chosen(string changed)
    {
        if (IndexIn(changed, OpenProduct, Items.Count) is { } opened)
        {
            return Choosing?.Index == opened ? Closed(opened) : this with { Choosing = new(opened) };
        }

        if (Choosing is not { } open)
        {
            return this;
        }

        return changed switch
        {
            PickProduct when Guid.TryParse(open.Picked, out Guid product) => Answered(open.Index, new(ProductId: product)),
            PickProduct when IndexIn(open.Picked, SameAsItem, Items.Count) is { } same && Items[same].Answer is { Name: not null } answer => Answered(open.Index, answer),
            NewProduct => this with { Choosing = new(open.Index, NewProductInput.Of(Items[open.Index].Answer)) },
            UseNewProduct when open.New is { } typed => typed.Read() is var read && read.IsSuccess
                ? Answered(open.Index, read.Value)
                : this with { Choosing = open with { New = read.Error } },
            NotAProduct => Answered(open.Index, new(NotAProduct: true)),
            NoAnswer => Answered(open.Index, null),
            BackToSearch => this with { Choosing = new(open.Index) },
            CloseProduct => Closed(open.Index),
            _ => this
        };
    }

    private ReceiptItemsInput Answered(int index, ReceiptItemAnswerRequest? answer) =>
        Closed(index) with { Items = [.. Items.Select((item, at) => at == index ? item with { Answer = answer } : item)] };

    private ReceiptItemsInput Closed(int index) => this with { Choosing = null, ProductInFocus = index };

    private static ReceiptItemAnswerRequest? AnswerIn(string text)
    {
        if (text.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ReceiptItemAnswerRequest>(text, Json) is { IsOneAnswer: true } answer ? answer : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What an item is, on a button that opens the choices.</summary>
/// <param name="Id">The button's ID.</param>
/// <param name="Label">The product, or "What is it?".</param>
/// <param name="Answer">The answer as its field holds it.</param>
/// <param name="Open">The change that opens or closes the choices.</param>
/// <param name="Error">What is wrong with the answer, or null.</param>
/// <param name="TakesFocus">Whether the focus goes to the button, because the choices were closed.</param>
/// <param name="Choices">The choices, or null when they aren't open.</param>
public sealed record ReceiptItemProduct(string Id, string Label, string Answer, string Open, string? Error, bool TakesFocus, ReceiptItemChoicesModel? Choices)
{
    /// <summary>The ID of the label, which is sent alone when a text is typed over.</summary>
    public string LabelId => $"{Id}-label";

    /// <summary>The ID of the choices.</summary>
    public string ChoicesId => $"{Id}-choices";
}

/// <summary>The choices for the item that is open.</summary>
/// <param name="Id">Their ID.</param>
/// <param name="Name">"item 3".</param>
/// <param name="Index">The item's place in the list, from 0.</param>
/// <param name="HasAnswer">Whether there is an answer to take away.</param>
/// <param name="SearchUrl">Where the search is sent.</param>
/// <param name="Results">What the search shows before anything is typed.</param>
/// <param name="New">The fields of a new product, or null while searching.</param>
public sealed record ReceiptItemChoicesModel(string Id, string Name, int Index, bool HasAnswer, string SearchUrl, ProductResultsModel Results, NewProductFormModel? New);

/// <summary>What is known about the products of a receipt's items.</summary>
/// <param name="Names">The names of the products that were chosen. One that isn't there any more is left out.</param>
/// <param name="Known">What the texts of the items are at this shop already.</param>
/// <param name="Groups">The groups there are, when a new product is typed.</param>
/// <param name="SearchUrl">Where a search for a product is sent.</param>
public sealed record ReceiptItemProducts(
    IReadOnlyDictionary<Guid, string> Names,
    IReadOnlyDictionary<string, ItemAnswer> Known,
    IReadOnlyList<MnlOption> Groups,
    string SearchUrl)
{
    /// <summary>Marks the items whose product isn't there any more.</summary>
    public void Refuse(ReceiptItemsInput input, FormErrors errors)
    {
        for (int index = 0; index < input.Items.Count; index++)
        {
            if (input.Items[index].Answer?.ProductId is { } id && !Names.ContainsKey(id))
            {
                errors.Add(IdOf(index), new ProductGoneError("product").Message);
            }
        }
    }

    /// <summary>What an item is.</summary>
    public ReceiptItemProduct Of(ReceiptItemsInput input, int index, FormErrors errors)
    {
        ReceiptItemInput item = input.Items[index];
        string id = IdOf(index);
        string number = index.ToString(CultureInfo.InvariantCulture);

        return new(
            id,
            LabelOf(item),
            ReceiptItemsInput.TextOf(item.Answer),
            $"{ReceiptItemsInput.OpenProduct}{number}",
            errors.For(id),
            index == input.ProductInFocus,
            input.Choosing is { } open && open.Index == index
                ? new($"{id}-choices", $"item {(index + 1).ToString(CultureInfo.InvariantCulture)}", index, item.Answer is not null, SearchUrl, Found(string.Empty, input, null), FormOf(open.New, input))
                : null);
    }

    /// <summary>
    /// What a search finds: the products that are new on this receipt, and those Menlo has. Before anything is typed only the
    /// new ones are listed.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="input">The items.</param>
    /// <param name="saved">What Menlo has, or null when nothing was typed.</param>
    public static ProductResultsModel Found(string text, ReceiptItemsInput input, ProductResultsModel? saved)
    {
        ProductResult[] fresh = [.. input.NewProducts.Where(product => product.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];

        return saved is null
            ? new(fresh, "Type a part of the product's name.")
            : fresh.Length == 0
                ? saved
                : ProductResultsModel.Of(
                    text,
                    [.. fresh, .. saved.Products.ExceptBy(fresh.Select(product => product.Name), product => product.Name, StringComparer.OrdinalIgnoreCase)],
                    saved.Message);
    }

    private static string IdOf(int index) => $"item-product-{index.ToString(CultureInfo.InvariantCulture)}";

    private string LabelOf(ReceiptItemInput item) => item.Answer switch
    {
        { NotAProduct: true } => new ItemAnswer(new NotAProduct()).Name,
        { ProductId: { } id } => Names.GetValueOrDefault(id, "What is it?"),
        { Name: { } name } => name,
        _ => Known.TryGetValue(item.Text, out ItemAnswer known) ? known.Name : "What is it?"
    };

    private NewProductFormModel? FormOf(NewProductInput? typed, ReceiptItemsInput input) => typed is null
        ? null
        : new(
            [
                .. input.NewGroups
                    .Where(name => !Groups.Any(group => string.Equals(group.Label, name, StringComparison.OrdinalIgnoreCase)))
                    .Select(name => new MnlOption($"{NewProductInput.NewGroupPrefix}{name}", name)),
                .. Groups
            ],
            typed.Name,
            typed.Group,
            typed.NewGroup,
            typed.Errors);
}
