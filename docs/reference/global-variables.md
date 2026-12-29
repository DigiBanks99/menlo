# Global Variables

A global variable is a figure from outside the household that any feature can use. There are two: the **interest rate**, which the bank charges on the home loan, and the **inflation rate**. A household member enters them in Settings.

A variable has values that each count from a date until the next one starts. A value has no end date, and there is one value for a date.

## Asking for a value

`IGlobalVariables` (`Menlo.Lib.GlobalVariables`) is all that a feature uses. `AddMenloApplication()` registers it.

```csharp
Dated<InterestRate>? today = await variables.GetAsync<InterestRate>(on: null, cancellationToken);
Dated<InterestRate>? inAugust = await variables.GetAsync<InterestRate>(new DateOnly(2027, 8, 15), cancellationToken);
```

The answer is the latest value that counts from the date or before it, with the date it counts from: `Value.Percent` is 10.25 for 10.25%. It is `null` when no value counts on that date. Without a date it is today in South Africa, by `BudgetCalendar.Today`.

What a value means is decided by the feature that asks. Adding, correcting or removing a value changes nothing else: no budget is worked out again.

## Adding a value

```csharp
Result<InterestRate, GlobalVariableError> rate = InterestRate.Create(10.25m);
Result<GlobalVariableValueId, GlobalVariableError> added = await variables.AddAsync(rate.Value, new DateOnly(2027, 6, 1), cancellationToken);
```

| Rule | Error |
| --- | --- |
| The interest rate is from 0 to 100 and the inflation rate from -100 to 100, each with at most two decimals | `InvalidPercentageError` |
| A variable has one value for a date. A unique index keeps this when two people add one at the same time | `DateTakenError` |

The date may be in the past or the future.

## Correcting and removing a value

```csharp
IReadOnlyList<GlobalVariableEntry> history = await variables.HistoryAsync(GlobalVariableKind.InterestRate, cancellationToken);
UnitResult<GlobalVariableError> corrected = await variables.CorrectAsync(history[0].Id, history[0].Version, rate.Value, new DateOnly(2027, 7, 1), cancellationToken);
UnitResult<GlobalVariableError> removed = await variables.RemoveAsync(history[0].Id, history[0].Version, cancellationToken);
```

`HistoryAsync` gives every value of a variable, the latest date first, with who changed it last and when. A correction changes the value, its date or both, by the rules of a new one; the variable it belongs to stays the same. A removed value is deleted for good, and the value before it counts again from that date.

Both take the version of the value that was read. It is the row's `xmin`, which PostgreSQL changes with every save.

| What happened since it was read | Error |
| --- | --- |
| Someone else changed the value | `ValueChangedError` |
| Someone else removed it | `ValueNotFoundError` |

In both cases nothing is saved.

## How values are kept

```mermaid
sequenceDiagram
  participant P as Settings page
  participant G as IGlobalVariables
  participant D as shared.global_variable_values
  participant F as Another feature
  P->>G: AddAsync(InterestRate 10.25, 1 June)
  G->>D: save kind, date and JSON
  F->>G: GetAsync of InterestRate on 15 August
  G->>D: latest row on or before 15 August
  D-->>G: 1 June, JSON
  G-->>F: InterestRate 10.25, counts from 1 June
```

`GlobalVariable` is a C# `union` with one type for each variable, and `GlobalVariableKind` names them. A row of `shared.global_variable_values` has the kind as text, the date in `counts_from`, the value as `jsonb` (`{"percent": 10.25}`), and who added and last changed it and when. The kind says which type to read the JSON as, so no type name is stored in it.

## Adding a variable

1. Add its kind to `GlobalVariableKind`, and a record for it in `ValueObjects` that implements `IGlobalVariable` and checks its own rules in `Create`.
2. Add the record to the `GlobalVariable` union.
3. Build. A `switch` over the union or the kind has no `_` arm and `CS8509` is an error, so the compiler shows every place that needs the new variable.

A value that isn't a percentage needs its own field in the Settings form.

## In Settings

`/settings/global-variables` shows each variable with today's value, the date it counts from and the next value that starts. **History** opens the list of all its values, where "Now" marks the one that counts today and "Coming" the ones that start later. **Edit** in a row opens the form for that value, and **Remove** in that form first asks, and says which value counts afterwards. The pages are in `src/api/Menlo.Api/Ui/Settings`.

| Address | Result | Policy |
| --- | --- | --- |
| `GET /settings` | Redirects to the first section | `CanViewBudget` |
| `GET /settings/global-variables` | The section. `?history={kind}` opens the history of that variable | `CanViewBudget` |
| `GET /settings/global-variables/{kind}/new` | The form in a panel, with the date on the first of next month | `CanEditBudget` |
| `POST /settings/global-variables/{kind}/values` | Saves. Answers with the section and a toast, or 422 with the form and its errors | `CanEditBudget` |
| `GET /settings/global-variables/values/{id}/edit` | The form for a value in a panel. `?remove=true` gives the question before a removal, which takes the form's place | `CanEditBudget` |
| `POST /settings/global-variables/values/{id}` | Saves the correction, and answers like a new value | `CanEditBudget` |
| `POST /settings/global-variables/values/{id}/remove` | Removes the value, and answers with the section and a toast | `CanEditBudget` |

`{kind}` is `interest-rate` or `inflation-rate`; any other isn't found. A value that doesn't exist isn't found either, and a toast says so. The form and the question carry the version: when someone else changed the value, they come back with 422, a message and the value as it is now. The percentage is accepted with a decimal point or a decimal comma. Someone who can only view sees the values and the history without the buttons.
