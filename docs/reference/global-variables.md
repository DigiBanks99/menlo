# Global Variables

A global variable is a figure from outside the household that any feature can use. There are three:

| Variable | Type | What a value holds |
| --- | --- | --- |
| **Interest rate** | `InterestRate` | The percentage the bank charges on the home loan |
| **Inflation rate** | `InflationRate` | The percentage prices went up by in a year |
| **Salary increase** | `SalaryIncrease` | For each member, the months in which their salary goes up, each with its percentage |

Year copy raises the budget lines that [follow inflation](../explanations/budget-domain.md#lines-that-follow-inflation) by the inflation rate, and plans them again when it changes.

A household member enters them in Settings. To add another variable, see [Add a global variable](../guides/global-variables-howto.md).

A variable has values that each count from a date until the next one starts. A value has no end date, and there is one value for a date.

## Asking for a value

`IGlobalVariables` (`Menlo.Lib.GlobalVariables`) is all that a feature uses. `AddMenloApplication()` registers it.

```csharp
Dated<InterestRate>? today = await variables.GetAsync<InterestRate>(on: null, cancellationToken);
Dated<InterestRate>? inAugust = await variables.GetAsync<InterestRate>(new DateOnly(2027, 8, 15), cancellationToken);
```

The answer is the latest value that counts from the date or before it, with the date it counts from: `Value.Percent` is 10.25 for 10.25%. It is `null` when no value counts on that date. Without a date it is today in South Africa, by `BudgetCalendar.Today`.

A salary increase answers for one member and month:

```csharp
Dated<SalaryIncrease>? salary = await variables.GetAsync<SalaryIncrease>(new DateOnly(2027, 7, 1), cancellationToken);
decimal? inJuly = salary?.Value.For(member, 7);
```

`For` gives the percentage, or `null` when the member has no increase in that month. `Increases` lists them all. The months come back every year until a new value starts. An increase in a month before the value's own date isn't part of it, so ask for each month with a date in that month.

What a value means is decided by the feature that asks. A feature that keeps what it works out is [told when a value changes](#when-a-value-changes).

## Adding a value

```csharp
Result<InterestRate, GlobalVariableError> rate = InterestRate.Create(10.25m);
Result<GlobalVariableSaved, GlobalVariableError> added = await variables.AddAsync(rate.Value, new DateOnly(2027, 6, 1), cancellationToken);
```

| Rule | Error |
| --- | --- |
| The interest rate is from 0 to 100 and the inflation rate from -100 to 100, each with at most two decimals | `InvalidPercentageError` |
| A salary increase has at least one increase | `NoIncreasesError` |
| An increase is from -100 to 100 with at most two decimals, and isn't 0 | `InvalidPercentageError`, `ZeroIncreaseError` |
| A month is from 1 to 12, and a member has it at most once | `InvalidMonthError`, `MonthTwiceError` |
| Everyone in a salary increase is a member | `UnknownMemberError` |
| A variable has one value for a date. A unique index keeps this when two people add one at the same time | `DateTakenError` |

The date may be in the past or the future.

## Correcting and removing a value

```csharp
IReadOnlyList<GlobalVariableEntry> history = await variables.HistoryAsync(GlobalVariableKind.InterestRate, cancellationToken);
Result<GlobalVariableSaved, GlobalVariableError> corrected = await variables.CorrectAsync(history[0].Id, history[0].Version, rate.Value, new DateOnly(2027, 7, 1), cancellationToken);
Result<GlobalVariableSaved, GlobalVariableError> removed = await variables.RemoveAsync(history[0].Id, history[0].Version, cancellationToken);
```

`HistoryAsync` gives every value of a variable, the latest date first, with who changed it last and when. A correction changes the value, its date or both, by the rules of a new one; the variable it belongs to stays the same. A removed value is deleted for good, and the value before it counts again from that date.

Both take the version of the value that was read. It is the row's `xmin`, which PostgreSQL changes with every save.

| What happened since it was read | Error |
| --- | --- |
| Someone else changed the value | `ValueChangedError` |
| Someone else removed it | `ValueNotFoundError` |

In both cases nothing is saved.

## When a value changes

A feature that keeps what it works out from a variable implements `IGlobalVariableObserver`:

```csharp
Task<IReadOnlyList<string>> BeforeSavingAsync(GlobalVariableChange change, CancellationToken cancellationToken);
```

`AddAsync`, `CorrectAsync` and `RemoveAsync` call every observer after their own checks and before they save. `GlobalVariableChange` has the variable, and answers for any date with the value that counted `Before` the change and the one that counts `After` it. `AllAfter` gives every value after it, for a feature that uses more than one.

- **One save.** What an observer changes is saved with the value, or neither is. An observer that throws stops the value from being saved.
- **A message.** An observer answers with a sentence for each result that changed. They are in `GlobalVariableSaved.Messages`, and Settings shows them in the toast after its own.
- **A budget that someone else changed at the same time** gives `PlanChangedError`. Nothing is saved, and the form keeps what was typed.

`InflationObserver` plans the budget lines that [follow inflation](../explanations/budget-domain.md#lines-that-follow-inflation) again. `InterestRateObserver` plans the [home loan](../explanations/budget-domain.md#the-home-loan) again.

## How values are kept

```mermaid
sequenceDiagram
  participant P as Settings page
  participant G as IGlobalVariables
  participant D as shared.global_variable_values
  participant O as Observers
  participant F as Another feature
  P->>G: AddAsync(InterestRate 10.25, 1 June)
  G->>O: BeforeSavingAsync
  O-->>G: sentences for the person
  G->>D: save kind, date and JSON, with what the observers changed
  F->>G: GetAsync of InterestRate on 15 August
  G->>D: latest row on or before 15 August
  D-->>G: 1 June, JSON
  G-->>F: InterestRate 10.25, counts from 1 June
```

`GlobalVariable` is a C# `union` with one type for each variable, and `GlobalVariableKind` names them. A row of `shared.global_variable_values` has the kind as text, the date in `counts_from`, the value as `jsonb` (`{"percent": 10.25}`, or `{"members": {"<member ID>": {"1": 5, "7": 6}}}`), and who added and last changed it and when. The kind says which type to read the JSON as, so no type name is stored in it.

## In Settings

`/settings/global-variables` shows each variable with today's value, the date it counts from and the next value that starts. **History** opens the list of all its values, where "Now" marks the one that counts today and "Coming" the ones that start later. **Edit** in a row opens the form for that value, and **Remove** in that form first asks, and says which value counts afterwards. The pages are in `src/api/Menlo.Api/Ui/Settings`.

| Address | Result | Policy |
| --- | --- | --- |
| `GET /settings` | Redirects to the first section | `CanViewBudget` |
| `GET /settings/global-variables` | The section. `?history={kind}` opens the history of that variable | `CanViewBudget` |
| `GET /settings/global-variables/{kind}/new` | The form in a panel, with the date on the first of next month, or of next year for the salary increase | `CanEditBudget` |
| `POST /settings/global-variables/{kind}/values` | Saves. Answers with the section and a toast, or 422 with the form and its errors | `CanEditBudget` |
| `GET /settings/global-variables/values/{id}/edit` | The form for a value in a panel. `?remove=true` gives the question before a removal, which takes the form's place | `CanEditBudget` |
| `POST /settings/global-variables/values/{id}` | Saves the correction, and answers like a new value | `CanEditBudget` |
| `POST /settings/global-variables/values/{id}/remove` | Removes the value, and answers with the section and a toast | `CanEditBudget` |

The form of the salary increase has a list of months and percentages for each member, and starts with today's increases, so a change to one member keeps the others'. **Add an increase** and **Remove** post the form to the same address with `addTo` or `removeAt`. The answer is the form with that change, and nothing is saved. The page shows "None" for a member without an increase, and leaves out someone who isn't a member any more.

`{kind}` is `interest-rate`, `inflation-rate` or `salary-increase`; any other isn't found. A value that doesn't exist isn't found either, and a toast says so. The form and the question carry the version: when someone else changed the value, they come back with 422, a message and the value as it is now. The percentage is accepted with a decimal point or a decimal comma. Someone who can only view sees the values and the history without the buttons.
