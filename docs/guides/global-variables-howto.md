# How-to: Add a Global Variable

A global variable is a figure from outside the household that any feature can use, with a value from a date until the next one starts. [Global Variables](../reference/global-variables.md) describes the contract. This guide shows when a figure is one, and how to add it. Its example is the salary increase, which holds more than a single percentage.

## When a figure is a global variable

It is one when all of these hold:

- More than one feature can use it, or it belongs to none.
- It changes on a date, and the old value still counts for the time before it.
- A person enters it.

It isn't one when it belongs to one budget line, payslip or loan: keep it there. A setting that has no date, such as a theme, isn't one either, and neither is a figure that Menlo works out.

The set is closed. A new variable is a change to the code, with its own type, and never a row that someone adds.

## 1. Write the type

Add a kind to `Enums/GlobalVariableKind.cs` in `Menlo.Lib.GlobalVariables`. Its name is stored with every value, so don't rename it later.

Add a record in `ValueObjects` that implements `IGlobalVariable`:

```csharp
public sealed record SalaryIncrease : IGlobalVariable
{
    public static GlobalVariableKind Kind => GlobalVariableKind.SalaryIncrease;

    public IReadOnlyList<MonthlyIncrease> Increases { get; }

    public static Result<SalaryIncrease, GlobalVariableError> Create(IReadOnlyCollection<MonthlyIncrease> increases) { ... }

    public decimal? For(UserId member, int month) => ...;
}
```

- **`Create` checks every rule** and returns a `GlobalVariableError` with a message for the person. `PercentageRule` has the rule for percentages. Errors are in `Errors/GlobalVariableError.cs`.
- **The type is written as JSON.** Give it a private constructor marked `[JsonConstructor]`, with one parameter for each property. When the JSON should look different, as it does for the salary increase, map it with a private property marked `[JsonInclude]`.
- **Two equal values must be equal.** A correction that changes nothing isn't saved. A record does this by itself, unless it holds a list: then write `Equals` and `GetHashCode`.
- **Behaviour goes on the type.** `For` is there because each feature that uses the salary increase asks that question.

A rule that needs the database can't be in the type. `GlobalVariableStore` checks that each member in a value exists.

## 2. Add it to the union and build

Add the type to `GlobalVariable`:

```csharp
public union GlobalVariable(InterestRate, InflationRate, SalaryIncrease)
```

Now build. A `switch` over the union has no `_` arm, and `CS8509` is an error, so the compiler stops at every place that needs the new variable. A project only builds once the one below it does, so expect three rounds:

| Round | File | What it needs |
| --- | --- | --- |
| `Menlo.Lib` | `GlobalVariable.cs` | The kind of the type |
| | `Entities/GlobalVariableJson.cs` | Writing it. Add reading it, just below: that goes by the kind |
| `Menlo.Application` | `GlobalVariableStore.cs` | The members it names, or `[]` |
| `Menlo.Api`, in `Ui/Settings` | `GlobalVariableUi.cs` | The variable's own class, see step 3 |
| | `GlobalVariableInputs.cs` | Its fields, filled in with a value |
| | `GlobalVariablePresentation.cs` | A value as text |

`Figure` in `GlobalVariablePresentation` gives a value that is a single figure, and `null` for any other. The messages then name the variable without the figure.

A test finds a type that isn't in the union (`EveryKindHasOneTypeAndEveryTypeOfTheUnionHasAKind`) or a variable that isn't in Settings (`EveryVariableIsInSettingsOnce`).

There is no migration. Values of every kind are in one table.

> **Watch out for null.** `null` converts to a union, and gives a value that no `switch` matches. Where an expression can be a `GlobalVariable` or nothing, cast it: `(GlobalVariable?)null`.

Go by the type and not by the kind. A kind is an enum, which can hold a number that has no name, so the compiler can't know that a `switch` over it is complete. Don't suppress that warning (`CS8524`): use the union, or a `_` arm that throws where only the kind is known, as when a row is read.

## 3. Add it to Settings

Two classes in `Ui/Settings` follow the type:

- **`GlobalVariableUi`** has one class for each variable, with its name, address and purpose, what its form starts with, and how its fields are read. The compiler asks for each of these. Add an instance to `All`, which has the order of the page.
- **`GlobalVariableInput`** has one record for each type, and holds the same things as the type. `ToValue` makes the type from it through `Create`, so the rules stay in one place.

```csharp
public sealed record MonthlyIncreaseInput(int Position, UserId Member, int Month, string Percent);
```

Only what a person types is text, so it can be shown again when it is wrong. The rest has the types of the backend. Fields that belong together share a name, such as `increases[2].member` and `increases[2].percent`, so they are read together.

A variable that is a single percentage derives from `PercentageInput` and uses the form as it is. Any other needs its fields in `GlobalVariableForm.razor`, and its value on the page in `GlobalVariableRow.For` and `GlobalVariablesSection.razor`.

## 4. Test it

- **The type**, in `Menlo.Lib.Tests`: each limit, its own behaviour, equality, and the JSON written and read back.
- **The store**, in `Menlo.Application.Tests`: a value saved and read back, and the value that counts on an earlier date.
- **The page**, in `Menlo.Api.Tests/Ui/Settings`: the value and "No value yet", the form as it opens, each thing that isn't allowed, and the history with a correction and a removal.
- **A browser test** in `SettingsBrowserTests`, when it has fields of its own.

`GlobalVariablesInTests` has a method that adds a value of each variable a page test needs, so add one there. Mark tests that use the shared database `[NotInParallel(GlobalVariablesInTests.Key)]`.

## 5. Update the docs

Add the variable to the table in [Global Variables](../reference/global-variables.md), its rules and its address, and its name to the [glossary](../../GLOSSARY.md).

## Use a value in a feature

Inject `IGlobalVariables`. Never read the table.

```csharp
Dated<SalaryIncrease>? salary = await variables.GetAsync<SalaryIncrease>(new DateOnly(year, month, 1), cancellationToken);
decimal? percent = salary?.Value.For(member, month);
```

- **Ask with the date you work on.** Without a date the answer is today's.
- **Handle none.** `null` means that nobody entered a value for that date, and it isn't 0%. Say so to the person, or leave out what depends on it.
- **The feature decides what a value does.** A frozen month never changes.

When the feature keeps what it works out, such as a planned amount, that has to follow a corrected value. Implement `IGlobalVariableObserver` and register it beside `InflationObserver` in `AddMenloApplication()`:

- **Go by the figure and not by the date.** Compare `change.Before<T>(date)` with `change.After<T>(date)` for the date your feature uses, and do nothing when they are the same. A feature that keeps several dated values, as the home loan does, compares its own with `change.AllAfter<T>()`.
- **Don't save.** Change tracked entities: the store saves them with the value.
- **Answer with whole sentences** that a person understands without the page beside them, one for each result that changed.

[When a value changes](../reference/global-variables.md#when-a-value-changes) has the contract.
