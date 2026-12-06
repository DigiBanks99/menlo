using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The rental units in the side rail's Year tools: the household's units, each renamable in place, and the form that
/// adds one. A rental unit belongs to the household, not to a year, so its addresses carry no year.
/// </summary>
/// <param name="Items">The rental units, by name; empty while there are none.</param>
/// <param name="Add">The form that adds a rental unit.</param>
/// <param name="Empty">What the list says while it is empty, or null while there are units.</param>
public sealed record BudgetRentalUnitsModel(IReadOnlyList<BudgetRentalUnitItem> Items, BudgetRentalUnitAddFormModel Add, string? Empty)
{
    /// <summary>The address of the household's rental units.</summary>
    public const string BaseUrl = $"{BudgetQuery.Path}/rental-units";

    /// <summary>The address of one rental unit.</summary>
    public static string Url(Guid rentalUnitId) => $"{BaseUrl}/{rentalUnitId}";

    /// <summary>The section for the household's rental units.</summary>
    public static BudgetRentalUnitsModel For(IReadOnlyList<RentalUnitDto> units) =>
        new([.. units.Select(BudgetRentalUnitItem.For)], BudgetRentalUnitAddFormModel.Blank, units.Count == 0 ? "No rental units yet." : null);
}

/// <summary>
/// A rental unit in the list.
/// </summary>
/// <param name="Id">The rental unit's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="EditUrl">The address of its rename form.</param>
/// <param name="EditLabel">The rename button's accessible name.</param>
public sealed record BudgetRentalUnitItem(Guid Id, string Name, string EditUrl, string EditLabel)
{
    /// <summary>The list item for a rental unit.</summary>
    public static BudgetRentalUnitItem For(RentalUnitDto unit) =>
        new(unit.Id, unit.Name, $"{BudgetRentalUnitsModel.Url(unit.Id)}/edit", $"Rename {unit.Name}");
}

/// <summary>
/// The form that adds a rental unit.
/// </summary>
/// <param name="Action">Where the form sends the new unit.</param>
/// <param name="Name">The name typed.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetRentalUnitAddFormModel(string Action, string Name, FormErrors Errors)
{
    /// <summary>The empty form.</summary>
    public static BudgetRentalUnitAddFormModel Blank { get; } = new(BudgetRentalUnitsModel.BaseUrl, string.Empty, FormErrors.None);

    /// <summary>The form with what was typed and what was wrong with it.</summary>
    public static BudgetRentalUnitAddFormModel With(string name, FormErrors errors) => Blank with { Name = name, Errors = errors };
}

/// <summary>
/// The form that renames a rental unit, in place of its row.
/// </summary>
/// <param name="Id">The rental unit's ID.</param>
/// <param name="Action">Where the form sends the new name.</param>
/// <param name="CancelUrl">The address of the unit's row, which cancelling restores.</param>
/// <param name="Name">The name typed, or the unit's own.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetRentalUnitEditFormModel(Guid Id, string Action, string CancelUrl, string Name, FormErrors Errors)
{
    /// <summary>The form for a rental unit, with what was typed and what was wrong with it.</summary>
    public static BudgetRentalUnitEditFormModel For(RentalUnitDto unit, string? name = null, FormErrors? errors = null) =>
        new(unit.Id, BudgetRentalUnitsModel.Url(unit.Id), BudgetRentalUnitsModel.Url(unit.Id), name ?? unit.Name, errors ?? FormErrors.None);
}
