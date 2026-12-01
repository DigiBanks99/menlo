# Budget Domain

The budget is being rebuilt. The first model, with a budget's draft, active and closed states, budget items with planned, realized and spent amounts, and payer and attribution splits, was removed by [Spec: Remove the shipped budget](https://github.com/DigiBanks99/menlo/issues/670), together with its endpoints, its pages and its tables. Its data was test data and was dropped.

What the new budget does, and why, is in [Requirement: Budgeting](https://github.com/DigiBanks99/menlo/issues/551); its terms are in [`GLOSSARY.md`](../../GLOSSARY.md). Each Spec of that Requirement writes back here what it built.

## A budget for a year

From [Spec: A budget year and its categories](https://github.com/DigiBanks99/menlo/issues/671):

- A **budget** (`Menlo.Lib.Budget.Entities.Budget`) covers one calendar year, from 1 to 9999. It has an ID and its year, and no status: it is planned from the moment it's made. It is audited, and not soft-deleted.
- There is **one budget per year**. The handler refuses a second one, and the unique index on `budget.budgets.year` refuses one that slips past the check, for example when two members create the same year at once.
- A budget has **categories** (`Menlo.Lib.Budget.Entities.Category`), added through `Budget.AddCategory`. A category has an ID, a name and an optional parent. They nest **at most two deep**: a top-level category may have subcategories, and a subcategory can't have its own. A name is trimmed, from 1 to 100 characters, and unique among its siblings, ignoring case, so "Insurance" may sit under both Home and Holiday. Categories are audited, not soft-deleted, and stored in `budget.categories`; a budget always loads with them.

### Endpoints

Every signed-in member may use them. While `Features:Budget` is off they answer 404. Errors are problem details with a `code`.

| Endpoint                  | Answers                                                                                              |
| ------------------------- | ---------------------------------------------------------------------------------------------------- |
| `POST /api/budgets`       | Body `{ "year": 2027 }`. 201 with `{ id, year, categories }` and a `Location` of `/api/budgets/{year}`; 409 `Budget.YearTaken` if the year has a budget; 400 `Budget.InvalidYear` for a year outside 1 to 9999 |
| `GET /api/budgets/{year}` | 200 with `{ id, year, categories }`, or 404 if the year has no budget                                 |
| `POST /api/budgets/{year}/categories` | Body `{ "name": "Electricity", "parentId": "<top-level category id>" }`, `parentId` optional. 201 with `{ id, name, parentId, children }` and a `Location` of `/api/budgets/{year}/categories/{id}`; 400 `Budget.InvalidCategoryName`; 404 `Budget.NotFound` if the year has no budget; 409 `Budget.CategoryNameTaken` if a sibling has the name; 422 `Budget.CategoryTooDeep` for a third level, or `Budget.CategoryNotFound` for a parent the budget doesn't have |
| `PATCH /api/budgets/{year}/categories/{categoryId}` | Body `{ "name": "House", "parentId": "<top-level category id>" }`, each property optional. 200 with `{ id, name, parentId, children }`; 400 `Budget.InvalidCategoryName`; 404 `Budget.NotFound` if the year has no budget, or `Budget.CategoryNotFound` if the budget has no such category; 409 `Budget.CategoryNameTaken` if a sibling at the new place has the name; 422 `Budget.CategoryTooDeep` for a parent that is a subcategory, `Budget.CategoryHasChildren` for a category with subcategories moved under a parent, `Budget.CategoryOwnParent` for a move under itself, or `Budget.CategoryNotFound` for a parent the budget doesn't have |

**Renaming and moving** go through `Budget.UpdateCategory`, and the category keeps its ID. A new name follows the rules of adding: trimmed, 1 to 100 characters, unique among its siblings ignoring case. A `parentId` that is a category's ID moves it under that top-level category; a `parentId` of `null` moves it to the top level; leaving `parentId` out leaves it where it is. A category that has subcategories can only go to the top level (it is refused under a parent, which keeps the two-level rule without moving its children). A name must be free at the place the category will be, and a category that keeps its own name doesn't clash with itself. Nothing changes unless every change in the request is allowed. A body with neither property changes nothing and answers 200.

A budget's `categories` are its top-level categories, by name, each with its subcategories, by name, in `children`.

`BudgetHandlers` in `src/api/Menlo.Api/Budget` does the work behind them, and the budget page calls the same handlers.

## Lines, payers and beneficiary tags

From [Spec: Lines and their monthly amounts](https://github.com/DigiBanks99/menlo/issues/680), as far as [Task: Add a budget line](https://github.com/DigiBanks99/menlo/issues/681) built it. Monthly amounts come with later Tasks.

- A **line** (`Menlo.Lib.Budget.Entities.Line`) is added through `Budget.AddLine` and is part of its budget. It has an ID, a name, a **category**, a **direction** (`income` or `expense`), a **line type** (`fixed`, `variable`, `provision` or `event`), **payers**, a **beneficiary** and **can be cut**, which is off unless asked for. It is audited, not soft-deleted, and stored in `budget.lines`; a budget always loads with its lines. A name is trimmed, from 1 to 100 characters. Two lines may share a name.
- A line sits in a **lowest-level category**: one without subcategories. A category that has subcategories, or that the budget doesn't have, refuses it.
- **Payers** are household members, each once, with a whole-percentage share from 1 to 100. The shares add to 100, and there is at least one payer. They are stored in `budget.line_payers`.
- A **household member** is someone who has signed in, so has a `User` record; Menlo keeps no member list of its own. A payer, or a member beneficiary, who has no `User` record is refused, and the database's foreign keys to `shared.users` back that up. Whether they exist is stored outside the budget, so the handler tells `Budget.AddLine` which of the people and tag a line names exist.
- A **beneficiary** (`Beneficiary`) is exactly one of a member, the household, or a beneficiary tag. It is stored on the line as its kind plus a member ID or a tag ID, filled only for its kind.
- A **beneficiary tag** (`BeneficiaryTag`) is a named stand-in for someone who doesn't sign in, typed once and reused by lines in every budget, so it is its own aggregate and not part of a budget. A name is trimmed, from 1 to 100 characters, and unique among tags, ignoring case. Renaming it keeps its ID, so every line that uses it follows. It is audited, not soft-deleted, and stored in `budget.beneficiary_tags`.

### Line endpoints

The same rules as the budget endpoints: every signed-in member may use them, they answer 404 while `Features:Budget` is off, and errors are problem details with a `code`.

| Endpoint | Answers |
| -------- | ------- |
| `POST /api/budgets/{year}/lines` | Body `{ categoryId, name, direction, lineType, payers: [{ userId, percent }], beneficiary: { memberId \| tagId \| household }, canBeCut }`, with `direction` and `lineType` as text and `canBeCut` optional. 201 with the line, in the same shape, and a `Location` of `/api/budgets/{year}/lines/{id}`. 400 `Budget.InvalidLineName`, `Budget.InvalidLineDirection`, `Budget.InvalidLineType`, `Budget.InvalidPayers` (none, repeated, a share outside 1 to 100, or shares that don't add to 100) or `Budget.InvalidBeneficiary` (none or more than one given); 404 `Budget.NotFound` if the year has no budget; 422 `Budget.CategoryNotFound`, `Budget.CategoryNotLowestLevel`, `Budget.PayerNotAMember`, `Budget.BeneficiaryNotAMember` or `Budget.BeneficiaryTagNotFound` |
| `GET /api/members` | 200 with the members who have signed in, by name, as `[{ id, displayName }]`, for the payer picker. It shows no email addresses |
| `GET /api/beneficiary-tags` | 200 with `[{ id, name }]`, by name |
| `POST /api/beneficiary-tags` | Body `{ "name": "..." }`. 201 with `{ id, name }` and a `Location` of `/api/beneficiary-tags/{id}`; 400 `Budget.InvalidBeneficiaryTagName`; 409 `Budget.BeneficiaryTagNameTaken` |
| `PATCH /api/beneficiary-tags/{id}` | Body `{ "name": "..." }`. 200 with `{ id, name }`; 400 `Budget.InvalidBeneficiaryTagName`; 404 `Budget.BeneficiaryTagNotFound`; 409 `Budget.BeneficiaryTagNameTaken` when another tag has the name. A tag may change the case of its own name |

`BudgetLineHandlers`, `MemberHandlers` and `BeneficiaryTagHandlers` in `src/api/Menlo.Api/Budget` do the work behind them, so the budget page can call the same handlers.

### The current month

`BudgetCalendar` in `Menlo.Lib.Budget` works out the **current month** by South African time (Africa/Johannesburg), from the app's `TimeProvider`, so a month freezes at local midnight on the 1st. It also says where a month of a year stands: **frozen** (before the current month), current, or ahead. Tests pin the clock with `TestWebApplicationFactory.Now`.

### Overrides

From [Task: Override one month](https://github.com/DigiBanks99/menlo/issues/690). An **override** (`Override`) replaces what a line's plan works out for one month, the current month or a later one. `Budget.Override` stores it on the line, at most one a month, in `budget.line_overrides`, and recalculates the line from the current month: `PlanCalculator.Calculate` puts overrides on top of the baseline. A later commit recalculates around it, so it stays. Each planned amount keeps the **calculated amount** beneath any override (`PlannedAmount.CalculatedAmount`, `budget.line_planned_amounts.calculated_amount`); without one the two are the same.

`PUT /api/budgets/{year}/lines/{id}/overrides/{month}` takes `{ amount }` and answers 200 with `{ lineId, month, amount, calculatedAmount }`; 400 `Budget.InvalidMonth` or `Budget.InvalidOverride` (an amount below zero); 404 `Budget.NotFound` or `Budget.LineNotFound`; 422 `Budget.OverrideMonthFrozen` before the current month. `BudgetPlanHandlers.OverrideAsync` does the work.

From [Task: Remove an override](https://github.com/DigiBanks99/menlo/issues/691). `Budget.RemoveOverride` takes the override off a month, the current month or a later one, and recalculates the line, so the month plans the calculated amount again: the latest one, including commits made after the override. An override on a frozen month stays. `DELETE /api/budgets/{year}/lines/{id}/overrides/{month}` answers 204; 400 `Budget.InvalidMonth`; 404 `Budget.NotFound`, `Budget.LineNotFound` or `Budget.OverrideNotFound` (the month has no override, so removing twice answers 404 the second time); 422 `Budget.OverrideMonthFrozen` before the current month. `BudgetPlanHandlers.RemoveOverrideAsync` does the work.

### Yearly changes

From [Task: Yearly change](https://github.com/DigiBanks99/menlo/issues/699). A **yearly change** (`YearlyChange`) raises or lowers a line's baseline from a month to December, by a percentage (10 is +10%) or an amount in rand, never both; a negative one is a fall, and a line never plans below R0. A percentage can't be below -100. It keeps its rate, so year copy can plan it again. `Budget.AddYearlyChange` stores it on the line in `budget.line_yearly_changes` and recalculates the line from the current month: `PlanCalculator.BaselineFor` applies the dated baseline first, then every yearly change that has started, in the order of the months they start in, and overrides stay on top. A later dated change moves the baseline beneath it, and the yearly change still applies. `Budget.RemoveYearlyChange` recalculates from the current month only, so frozen months keep what they planned.

`POST /api/budgets/{year}/lines/{id}/yearly-changes` takes `{ fromMonth, percent | amount }` and answers 201 with `{ id, lineId, fromMonth, percent, amount, months }`, the months being what the line now plans from the current month; 400 `Budget.InvalidMonth` or `Budget.InvalidYearlyChange` (not exactly one of percent and amount, or a percentage below -100); 404 `Budget.NotFound` or `Budget.LineNotFound`; 422 `Budget.YearlyChangeMonthFrozen` before the current month. `DELETE …/yearly-changes/{changeId}` answers 204, or 404 `Budget.NotFound`, `Budget.LineNotFound` or `Budget.YearlyChangeNotFound`. The plan endpoint lists each line's yearly changes. `BudgetPlanHandlers` does the work.

From [Task: Event line amounts](https://github.com/DigiBanks99/menlo/issues/692). An **event line** (`LineType.Event`) has amounts only in the months chosen for it, and every other month plans R0. An `EventAmount` is absolute, not a change to a baseline: event lines have no baseline, so `PlanCalculator.Calculate` ignores their dated changes and plans the month's event amount or R0, with an override still on top. `Budget.SetEventAmount` stores it on the line, at most one a month, in `budget.line_event_amounts`, and recalculates the line from the current month; setting a month again replaces it. `Budget.RemoveEventAmount` takes a month's amount away, so it plans R0 again. Both refuse a frozen month, and a line that isn't an event line. A line edited away from event keeps its stored amounts but plans its baseline again.

`PUT /api/budgets/{year}/lines/{id}/event-amounts/{month}` takes `{ amount }` and answers 200 with `{ lineId, month, amount }`; 400 `Budget.InvalidMonth` or `Budget.InvalidEventAmount` (an amount below zero); 404 `Budget.NotFound` or `Budget.LineNotFound`; 422 `Budget.EventAmountMonthFrozen` before the current month, or `Budget.NotAnEventLine`. `DELETE` on the same route answers 204; 400 `Budget.InvalidMonth`; 404 `Budget.NotFound`, `Budget.LineNotFound` or `Budget.EventAmountNotFound` (removing twice answers 404 the second time); 422 `Budget.EventAmountMonthFrozen` or `Budget.NotAnEventLine`. `BudgetPlanHandlers.SetEventAmountAsync` and `RemoveEventAmountAsync` do the work.

### Triggers

From [Task: Triggers](https://github.com/DigiBanks99/menlo/issues/704). A **trigger** (`Trigger`) is something the household expects to happen, such as a new school: a name of at most 90 characters, an expected month from 1 to 12 that is the current month or later, and a state, `Expected` or `Realized`. There is one kind of trigger. It belongs to its budget, is stored in `budget.triggers` and is only changed through the budget: `AddTrigger`, `UpdateTrigger` (rename, move or both), `RealizeTrigger` and `RemoveTrigger`. Realizing a trigger doesn't move its month and doesn't change the plan by itself, and realizing one that has happened changes nothing. A trigger can't be set or moved before the current month, since those months are frozen.

Moving a trigger is a commit: the lines whose conditional changes follow it are recalculated from the current month, and months before it keep what they planned. A trigger with conditional changes can't be removed; its changes go first.

`POST /api/budgets/{year}/triggers` takes `{ name, expectedMonth }` and answers 201 with `{ id, name, expectedMonth, state }`. `PATCH …/{id}` takes `{ name?, expectedMonth? }` and answers 200. `POST …/{id}/realize` answers 200 with the trigger, and `DELETE …/{id}` answers 204. `GET …/triggers` lists them, earliest month first. Refusals are 400 `Budget.InvalidTriggerName` or `Budget.InvalidMonth`; 404 `Budget.NotFound` or `Budget.TriggerNotFound`; 409 `Budget.TriggerHasConditionalChanges` on delete; and 422 `Budget.TriggerMonthFrozen` for a month before the current one. `BudgetTriggerHandlers` does the work.

### Conditional changes

From [Task: Conditional changes on a trigger](https://github.com/DigiBanks99/menlo/issues/705). A **conditional change** (`ConditionalChange`) raises or lowers a line's amount from the month of a trigger onwards, by a percentage (10 is +10%) or an amount in rand, never both; a line never plans below R0, and a percentage can't be below -100. It stores the trigger, not a month, so it moves when the trigger does. `Budget.AddConditionalChange` stores it on the line in `budget.line_conditional_changes` and recalculates the line from the current month. In `PlanCalculator`, it applies after the baseline and the yearly changes and under any override, in the order of the trigger months. A realized trigger's changes still apply, since realizing doesn't change the plan; year copy folds them into next year's baseline. Event lines plan their own amounts, so a conditional change has no effect on them.

`POST /api/budgets/{year}/lines/{id}/conditional-changes` takes `{ triggerId, percent | amount }` and answers 201 with `{ id, lineId, triggerId, percent, amount, months }`, the months being what the line now plans from the current month; 400 `Budget.InvalidConditionalChange` (not exactly one of percent and amount, or a percentage below -100); 404 `Budget.NotFound`, `Budget.LineNotFound` or `Budget.TriggerNotFound`. `DELETE …/conditional-changes/{changeId}` answers 204, or 404 `Budget.NotFound`, `Budget.LineNotFound` or `Budget.ConditionalChangeNotFound`, and recalculates from the current month only. The plan endpoint lists each line's conditional changes. `BudgetPlanHandlers` does the work.

### Year copy

From [Spec: Year copy](https://github.com/DigiBanks99/menlo/issues/717), as far as [Task: Copy a budget to next year](https://github.com/DigiBanks99/menlo/issues/718) and [Task: Plan yearly changes again](https://github.com/DigiBanks99/menlo/issues/719) built it. The checklist of triggers, event lines and all-year-R0 lines come with later Tasks.

- `Budget.CopyToNextYear` makes next year's budget from a year's. It has the same **categories**, under the same parents and set up where these are, and the same **lines** and **payslips**, each under a new ID. Last year's budget doesn't change.
- **Line identity across years**: each copied line keeps `CopiedFromLineId`, the line of last year's budget it came from, stored in `budget.lines.copied_from_line_id`. A line added to a budget has none. If last year's line is removed later, the copy stays and only forgets where it came from (the foreign key sets itself to null).
- A copied line's **baseline** is its December baseline last year, with every dated change and yearly change applied, as one dated change from January. **All twelve months are planned** at it, since next year is entirely open at copy time (ADR-008). A line ended with a change to R0 is copied at R0.
- **Yearly changes are planned again at last year's rate**: each copied line gets its own yearly change (a new ID) from the same month, with the same percentage or amount, on top of that baseline. Next year starts at last year's December amount and rises again from the same month, so +10% from June is 1,000, 1,100 from June, then 1,100, 1,210 from June.
- **Overrides and actuals stay behind**: no overrides, payments or splits are copied, and each planned amount's calculated amount is the same as its amount.
- **Copying when next year has a budget is refused**; there's no merge. The handler checks first, and the unique index on `year` refuses one that slips past the check.

| Endpoint | Answers |
| -------- | ------- |
| `POST /api/budgets/{year}/copy` | No body. 201 with next year's `{ id, year, categories }` and a `Location` of `/api/budgets/{year + 1}`; 404 `Budget.NotFound` if the year has no budget; 409 `Budget.YearTaken` if next year already has one; 400 `Budget.InvalidYear` when the year is 9999 |

`BudgetHandlers.CopyToNextYearAsync` does the work behind it.

### The budget page

`/budgets` (in `src/api/Menlo.Api/Ui/Budgets`) shows one year, from `?year=`, or the current year when that is missing or not a budget year. Like the JSON endpoints, it answers with the "not found" page while `Features:Budget` is off, and every signed-in member may use it.

- **A year with no budget** offers to create it. The button posts the year to `POST /budgets`, which creates it with `BudgetHandlers` and goes to the year's page with a toast. If someone else made it first, it goes there all the same; a year that can't be a budget year gets an error toast.
- **The year picker** lists the years that have a budget, plus the year shown. It is hidden while no year has one.
- **A year with a budget** shows its frame, from the views prototype's variant D:
  - the **month strip**: the twelve months and the year, with frozen months shaded and the current month marked (`aria-current="date"`)
  - the **year grid**: a Category column, a column per month marked the same way, and the year, with a row per category. A subcategory's row sits right under its parent's and is indented. A top-level row has a button that opens the add form with that category chosen as the parent, a category that holds lines (one with no subcategories) has a pencil that opens its form under its row, and every row has a menu button (⋯) that opens the category's panel. Each line sits in a row under its category's, indented one step further, with its planned amount for each month and the year's total, from `BudgetPlanHandlers.GetAsync` (the same handler as `GET /api/budgets/{year}/plan`). An income line says "Income" beside its name. The cells are read-only text: amounts change through the category's form. A category row's own month cells stay empty; with no categories the grid says so.
  - the **add-category form**, under the grid (`BudgetCategoryForm`): a name, and an optional parent chosen from the top-level categories. It posts to `POST /budgets/{year}/categories`, which calls `BudgetHandlers.AddCategoryAsync`, the same handler as the JSON endpoint. A refused name (blank, too long or taken among its siblings) shows on the name, and a refused parent (a subcategory, or not in the budget) on the parent, with a 422 that swaps the form for itself and keeps what was typed. A year with no budget shows the reason on the form. A saved category shows a toast and raises `budget-changed` (`UiEvents.BudgetChanged`), which reloads the budget frame, so the new row appears and the form empties. `GET /budgets/{year}/categories/new?parentId=` returns the form with a parent chosen. Both routes sit behind `Features:Budget`.
  - the **category form** (`BudgetPlanForm`), in a row under its category's when its pencil is used. The open form is in the URL (`?edit={categoryId}`), so the pencil and Cancel are links that swap only the frame. It holds one "From" month, offering the current month to December (every month of a later year, none of a past one), and each line's monthly amount, filled in with what the line plans in that month. Choosing another month asks `GET /budgets/{year}/categories/{id}/commits/form` for the form again: each line shows the new month's amount, unless something else was typed for it, which stays. Saving posts `POST /budgets/{year}/categories/{id}/commits`, which commits every line's amount from that month through `BudgetPlanHandlers.CommitAsync` (the same handler as `POST /api/budgets/{year}/commits`), so the category is marked set up. A frozen month or an amount that isn't one, or is below zero, comes back on its field with a 422 that keeps what was typed. A save shows a toast and reloads the frame (`HX-Location`) with the next category that holds lines and isn't set up open, after this one and then from the top, or with none open. A category with no lines yet, or a past year, says so and offers no Save. Both routes sit behind `Features:Budget`.
  - the **line panel** (`BudgetLinePanel`), opened from the category form into the shell's panel host, which it shares with the category panel. The form's "Add a line to …" button (not offered for a past year) asks `GET /budgets/{year}/categories/{id}/lines/new`, and the ⋯ beside each line's amount asks `GET /budgets/{year}/lines/{lineId}/edit`. Its line form (`BudgetLineForm`) holds the name, the direction (only when adding: it can't change), the line type, the payers as repeated rows of a signed-in member and a whole-percent share with a running total (`data-mnl-rows`), who it is for (the household, a member, a beneficiary tag, or a new tag typed beside it, which is made once and reused, ignoring case), and can be cut. A new line starts as a fixed expense for the household, paid in full by the member signed in. Changing a line also offers its category, any lowest-level category, labelled with its parent; moving it keeps every month's amount. Adding posts `POST /budgets/{year}/lines` and changing puts `PUT /budgets/{year}/lines/{lineId}`, which call `BudgetLineHandlers.AddLineAsync` and `EditLineAsync`, the same handlers as the JSON endpoints. The form checks the name, the type, the direction and that the shares are whole, one row per member and add to 100 before anything is saved; a payer who has never signed in, or a category with subcategories, is refused by the handler. Either comes back on its field with a 422 that keeps what was typed. Below it, the remove form (`BudgetLineRemoveForm`) sends `DELETE /budgets/{year}/lines/{lineId}` (`RemoveLineAsync`); a line with payments, or an amount planned in a frozen month, stays and the reason shows above the button with a 422. A change closes the panel, shows a toast and raises `budget-changed`, so the frame reloads with the category form still open; amounts typed in that form and not yet saved are lost. A line that has gone says so and reloads the frame. Every route sits behind `Features:Budget`.
  - the **category panel** (`BudgetCategoryPanel`), from a row's menu button: `GET /budgets/{year}/categories/{id}/edit` returns it into the shell's panel host. It holds two forms, each answering on its own:
    - **rename and move** (`BudgetCategoryEditForm`): the name, and the parent, chosen from the other top-level categories or none for the top level. It sends `PUT /budgets/{year}/categories/{id}`, which calls `BudgetHandlers.UpdateCategoryAsync`, so the category keeps its ID. A refused name shows on the name, and a refused move (under a subcategory, or a category with subcategories moved under a parent) on the parent, with a 422 that swaps the form for itself.
    - **remove** (`BudgetCategoryRemoveForm`): sends `DELETE /budgets/{year}/categories/{id}`, which calls `BudgetHandlers.RemoveCategoryAsync`. A category that isn't empty stays, and the reason shows above the button with a 422.

    A saved change or a removal shows a toast, closes the panel and raises `budget-changed`. A category or year that has gone since the page loaded gets an error toast, closes the panel and raises `budget-changed` too, so the grid catches up. All three routes sit behind `Features:Budget`.
  - the **side rail**: a column of icons on the grid's left edge for proposals, triggers, the set-up checklist, the year tools, "Who it is for", and how to read the grid. An icon opens its section in a panel over the grid. The open section is in the URL (`?panel=`), and htmx swaps only the frame. The **set-up checklist** (`BudgetChecklist`, `?panel=checklist`) shows "x of y set up" with a progress bar, counting the categories that hold lines: those with no subcategories, including one with no lines yet, since adding its first line and saving its form is how it gets set up. Below it are the categories not yet set up, in the grid's order. Each is a link to the page with its form open (`?panel=checklist&edit={categoryId}`), so the checklist stays open, and the one whose form is open is marked. Saving a form reloads the frame, so the count goes up and the next category opens. The checklist reads `IsSetUp` from the same plan as the grid. The Payments section and the checklist are filled; the other sections are empty until their Specs fill them.

## Rental units

From [Spec: Rental units and the rental view](https://github.com/DigiBanks99/menlo/issues/742):

- A **rental unit** (`Menlo.Lib.Budget.Entities.RentalUnit`) is a part of the property that the household lets to a tenant. It has an ID and a name. It belongs to the household, not to a budget, so it carries across years. It is audited, and not soft-deleted.
- Its **name** is a label of 1 to 100 characters, with leading and trailing spaces dropped. Renaming it is an edit, not a dated change, and never changes its identity. Names don't have to be unique.

### Rental unit endpoints

Like the budget endpoints, every signed-in member may use them, they answer 404 while `Features:Budget` is off, and errors are problem details with a `code`.

| Endpoint                        | Answers                                                                                              |
| ------------------------------- | ---------------------------------------------------------------------------------------------------- |
| `POST /api/rental-units`        | Body `{ "name": "Garden flat" }`. 201 with `{ id, name }` and a `Location` of `/api/rental-units/{id}`; 400 `RentalUnit.InvalidName` for a blank name or one over 100 characters |
| `GET /api/rental-units`         | 200 with every rental unit, `[{ id, name }]`, by name                                                |
| `GET /api/rental-units/{id}`    | 200 with `{ id, name }`, or 404                                                                       |
| `PATCH /api/rental-units/{id}`  | Body `{ "name": "Cottage" }`. 200 with `{ id, name }`; a name left out keeps the one it has; 400 `RentalUnit.InvalidName`; 404 for an unknown ID |

`RentalUnitHandlers` in `src/api/Menlo.Api/Budget` does the work behind them.

## Not built yet

- Rental shares, utility recovery and the rental view, and what the month strip and side rail show of them. CD's default for `Features:Budget` is `false`.
- Carrying seasonal variations and proposals at year copy: neither exists yet ([Task: Seasonal variation](https://github.com/DigiBanks99/menlo/issues/700), [Task: Create, rename and drop a proposal](https://github.com/DigiBanks99/menlo/issues/709)), so year copy has nothing of them to carry. Whichever of those Tasks lands adds its layer to `Budget.CopyToNextYear`.
