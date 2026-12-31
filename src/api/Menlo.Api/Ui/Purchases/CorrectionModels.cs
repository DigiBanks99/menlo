using Menlo.Ui.Components;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The panel that corrects one product, text, item or group.
/// </summary>
/// <param name="Title">What is corrected.</param>
/// <param name="Step">What the panel asks.</param>
public sealed record CorrectionModel(string Title, CorrectionStep Step)
{
    /// <summary>The id of the element with the step.</summary>
    public const string StepId = "correction";

    /// <summary>The selector of the step.</summary>
    public const string Selector = $"#{StepId}";

    /// <summary>Whether a request comes from another step of the panel, so that only the step is swapped.</summary>
    public static bool IsStep(HttpRequest request) => request.Headers["HX-Target"] == StepId;

    /// <summary>The attributes of a link or form that shows another step.</summary>
    /// <param name="url">The step's address.</param>
    public static IReadOnlyDictionary<string, object> GoTo(string url) => Swap("hx-get", url, "replace");

    /// <summary>
    /// The attributes of a form that saves. What is wrong comes back to the step. A second press while the first is on its
    /// way is dropped.
    /// </summary>
    /// <param name="url">The address.</param>
    public static IReadOnlyDictionary<string, object> Send(string url) => Swap("hx-post", url, "drop");

    private static Dictionary<string, object> Swap(string method, string url, string sync) => new()
    {
        [method] = url,
        ["hx-target"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = $"{Selector}:{sync}"
    };
}

/// <summary>
/// Asks for another name.
/// </summary>
/// <param name="Action">Where it is saved.</param>
/// <param name="Name">The name, or what was typed.</param>
/// <param name="Error">Why it is refused, or <see langword="null"/>.</param>
/// <param name="Join">Joining with the one that has the name already, or <see langword="null"/>.</param>
public sealed record RenameStep(string Action, string Name, string? Error = null, JoinInstead? Join = null)
{
    /// <summary>The field with the name.</summary>
    public const string Field = "name";
}

/// <summary>A link that joins two instead of giving one the name of the other.</summary>
/// <param name="Text">What it says.</param>
/// <param name="Url">Where it goes.</param>
public sealed record JoinInstead(string Text, string Url);

/// <summary>
/// Asks for a product.
/// </summary>
/// <param name="Question">What is asked.</param>
/// <param name="Afterwards">What happens when one is chosen.</param>
/// <param name="Results">The products before anything is typed.</param>
/// <param name="SearchUrl">Where they are searched.</param>
/// <param name="Choose">The attributes of the form that a product is chosen in.</param>
/// <param name="OffersNotAProduct">Whether it can also be not a product.</param>
/// <param name="ForEvery">What a member can choose for all items with the same text, or <see langword="null"/>.</param>
public sealed record PickProductStep(
    string Question,
    string Afterwards,
    ProductResultsModel Results,
    string SearchUrl,
    IReadOnlyDictionary<string, object> Choose,
    bool OffersNotAProduct = false,
    string? ForEvery = null)
{
    /// <summary>The field that says whether the product is for all items with the same text.</summary>
    public const string ForEveryField = "for-every";

    /// <summary>The id of the form that a product is chosen in.</summary>
    public const string FormId = "correction-products";
}

/// <summary>
/// Asks for a group.
/// </summary>
/// <param name="Question">What is asked.</param>
/// <param name="Groups">The groups to pick from.</param>
/// <param name="Group">The one that is picked, or <see langword="null"/>.</param>
/// <param name="Submit">What the button says.</param>
/// <param name="Choose">The attributes of the form.</param>
/// <param name="Error">Why it is refused, or <see langword="null"/>.</param>
public sealed record PickGroupStep(
    string Question,
    IReadOnlyList<MnlOption> Groups,
    string? Group,
    string Submit,
    IReadOnlyDictionary<string, object> Choose,
    string? Error = null);

/// <summary>
/// Asks to confirm a join, which can't be undone.
/// </summary>
/// <param name="Question">What is asked.</param>
/// <param name="Afterwards">What goes where, and what disappears.</param>
/// <param name="Action">Where it is saved.</param>
/// <param name="Field">The field with the one that stays.</param>
/// <param name="Value">The one that stays.</param>
/// <param name="BackUrl">The step where another one can be chosen.</param>
public sealed record ConfirmJoinStep(string Question, string Afterwards, string Action, string Field, string Value, string BackUrl);

/// <summary>
/// What the panel asks.
/// </summary>
public union CorrectionStep(RenameStep, PickProductStep, PickGroupStep, ConfirmJoinStep);
