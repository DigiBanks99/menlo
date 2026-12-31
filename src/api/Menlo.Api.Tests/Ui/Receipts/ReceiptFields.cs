using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>The fields of a receipt's payment form, those of the items beside it included, in the page's order.</summary>
internal sealed record ReceiptFields(IReadOnlyList<KeyValuePair<string, string>> All)
{
    public static ReceiptFields Of(IHtmlDocument page) => new(
    [
        .. page.QuerySelectorAll("#receipt-payment-form [name], [name][form='receipt-payment-form']").Select(field => new KeyValuePair<string, string>(
            field.GetAttribute("name")!,
            field is IHtmlSelectElement select ? select.Value : ((IHtmlInputElement)field).Value))
    ]);

    // What a browser has after an answer: the form is swapped, and the list only when it was sent
    public ReceiptFields After(IHtmlDocument answer) => answer.FindByTestId("receipt-items") is not null
        ? Of(answer)
        : new([.. Of(answer).All, .. All.Where(field => field.Key == "items" || field.Key.StartsWith("item-", StringComparison.Ordinal) || field.Key.StartsWith("discount-", StringComparison.Ordinal))]);

    public ReceiptFields With(string name, int index, string value)
    {
        List<KeyValuePair<string, string>> all = [.. All];
        int at = all.Select((field, position) => (field, position)).Where(field => field.field.Key == name).ElementAt(index).position;
        all[at] = new(name, value);
        return new(all);
    }

    public KeyValuePair<string, string>[] Posted(params KeyValuePair<string, string>[] more) => [.. All, .. more];
}
