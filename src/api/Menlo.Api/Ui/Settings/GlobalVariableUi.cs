using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// One global variable as Settings shows it. Each type in <see cref="GlobalVariable"/> has one of these beside it.
/// </summary>
internal abstract class GlobalVariableUi
{
    private static readonly InterestRateUi InterestRate = new();
    private static readonly InflationRateUi InflationRate = new();
    private static readonly SalaryIncreaseUi SalaryIncrease = new();

    /// <summary>Every variable, in the order shown.</summary>
    public static IReadOnlyList<GlobalVariableUi> All { get; } = [InterestRate, InflationRate, SalaryIncrease];

    /// <summary>Which variable this is.</summary>
    public abstract GlobalVariableKind Kind { get; }

    /// <summary>The variable's name in an address.</summary>
    public abstract string Slug { get; }

    /// <summary>The variable's name.</summary>
    public abstract string Name { get; }

    /// <summary>One line on what the variable is for.</summary>
    public abstract string Purpose { get; }

    /// <summary>The variable an address names, or null when it names none.</summary>
    public static GlobalVariableUi? Find(string? slug) => All.FirstOrDefault(variable => variable.Slug == slug);

    /// <summary>The variable that a value is of.</summary>
    public static GlobalVariableUi Of(GlobalVariable value) => value switch
    {
        Lib.GlobalVariables.ValueObjects.InterestRate => InterestRate,
        Lib.GlobalVariables.ValueObjects.InflationRate => InflationRate,
        Lib.GlobalVariables.ValueObjects.SalaryIncrease => SalaryIncrease
    };

    /// <summary>The date the form that adds a value starts with: the first of next month.</summary>
    /// <param name="today">Today in South Africa.</param>
    public virtual DateOnly SuggestedDate(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddMonths(1);

    /// <summary>What the form that adds a value starts with.</summary>
    public abstract Task<GlobalVariableInput> StartAsync(IGlobalVariables variables, CancellationToken cancellationToken);

    /// <summary>What a person typed in the variable's fields.</summary>
    public abstract GlobalVariableInput Read(IFormCollection form);
}

/// <summary>The interest rate in Settings.</summary>
internal sealed class InterestRateUi : GlobalVariableUi
{
    /// <inheritdoc />
    public override GlobalVariableKind Kind => GlobalVariableKind.InterestRate;

    /// <inheritdoc />
    public override string Slug => "interest-rate";

    /// <inheritdoc />
    public override string Name => "Interest rate";

    /// <inheritdoc />
    public override string Purpose => "What the bank charges on the home loan.";

    /// <inheritdoc />
    public override Task<GlobalVariableInput> StartAsync(IGlobalVariables variables, CancellationToken cancellationToken) =>
        Task.FromResult<GlobalVariableInput>(new InterestRateInput(string.Empty));

    /// <inheritdoc />
    public override GlobalVariableInput Read(IFormCollection form) => new InterestRateInput(PercentageInput.PercentOf(form));
}

/// <summary>The inflation rate in Settings.</summary>
internal sealed class InflationRateUi : GlobalVariableUi
{
    /// <inheritdoc />
    public override GlobalVariableKind Kind => GlobalVariableKind.InflationRate;

    /// <inheritdoc />
    public override string Slug => "inflation-rate";

    /// <inheritdoc />
    public override string Name => "Inflation rate";

    /// <inheritdoc />
    public override string Purpose => "How much prices went up by in a year.";

    /// <inheritdoc />
    public override Task<GlobalVariableInput> StartAsync(IGlobalVariables variables, CancellationToken cancellationToken) =>
        Task.FromResult<GlobalVariableInput>(new InflationRateInput(string.Empty));

    /// <inheritdoc />
    public override GlobalVariableInput Read(IFormCollection form) => new InflationRateInput(PercentageInput.PercentOf(form));
}

/// <summary>The salary increase in Settings.</summary>
internal sealed class SalaryIncreaseUi : GlobalVariableUi
{
    /// <inheritdoc />
    public override GlobalVariableKind Kind => GlobalVariableKind.SalaryIncrease;

    /// <inheritdoc />
    public override string Slug => "salary-increase";

    /// <inheritdoc />
    public override string Name => "Salary increase";

    /// <inheritdoc />
    public override string Purpose => "The months in which each member's salary goes up, and by how much.";

    /// <summary>The first of next year, because the months are for a whole year.</summary>
    /// <param name="today">Today in South Africa.</param>
    public override DateOnly SuggestedDate(DateOnly today) => new(today.Year + 1, 1, 1);

    /// <summary>Today's increases, so that whoever changes one member's keeps the others'.</summary>
    public override async Task<GlobalVariableInput> StartAsync(IGlobalVariables variables, CancellationToken cancellationToken) =>
        await variables.GetAsync<SalaryIncrease>(on: null, cancellationToken) is { } today
            ? SalaryIncreaseInput.For(today.Value)
            : new SalaryIncreaseInput([]);

    /// <inheritdoc />
    public override GlobalVariableInput Read(IFormCollection form) => SalaryIncreaseInput.Read(form);
}
