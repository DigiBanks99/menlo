---
name: menlo-categories-and-lines
description: Turns the rows of a budget workbook into Menlo categories, lines and monthly amounts through the Menlo connector. Use it whenever you create or fill a budget in Menlo, add a category or a line, choose a line's type (fixed, variable, provision or event), or decide which workbook rows to leave out, even if the user only says "put this sheet into Menlo" or "add this cost to the budget".
---

# Categories, lines and amounts

A Menlo budget is a tree of categories (two levels at most) holding lines. Each line has a type, payers, a beneficiary and twelve monthly amounts.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget`, or from the last write's answer. Each item is checked on its own: accepted items are saved and a refused item comes back with a `code` and a `reason`. Fix the refused ones and send only those again. A stale or missing `version` refuses the whole call (`Budget.Changed`): read the budget again. A month before the current month is frozen and can't be written. A year with no budget is refused with `Budget.NotFound`: call `create_budget` first.

## What a workbook row becomes

- **A topic becomes a category.** Housing, Transport, Insurance, Children. The person who pays is not a category (see menlo-who-pays), and neither is a child (see menlo-beneficiary).
- **A row that adds up other rows is not imported.** Totals, subtotals, "total expenses", the balance and the savings row are roll-ups: Menlo adds a category's lines up itself, and savings is the household's net, with no lines of its own. Write only the rows that hold their own amounts.
- **A row of amounts becomes a line** in the lowest-level category. A category that already has lines can't get subcategories, so decide the tree before the first line.
- Payslip rows (earnings, pension, tax, net pay) are not ordinary lines: use menlo-payslip. Rental income and the costs a rental unit shares: menlo-rental-unit.

## Choosing a line's type

| Type | Use it when | Amounts |
| --- | --- | --- |
| `fixed` | The same amount every month (rent, a subscription, a bond payment) | `commit_amounts` |
| `variable` | Spending that moves from month to month (groceries, fuel) | `commit_amounts` |
| `provision` | A yearly amount set aside a bit at a time (annual insurance, holiday savings) | `commit_amounts` |
| `event` | Amounts only in a few fixed months (a car service, a licence renewal, a quarterly activity). See menlo-event-line | `set_event_amounts` |

Income lines use the same types. `canBeCut` is always `false`: the household decides later what can be cut, so never turn it on yourself.

**Ask before writing a category.** Before you write a category, show the household member the category's lines, each with the type you chose and a short reason, then stop and wait for their answer. Apply what they correct. When you don't know which type fits (a row that is the same most months but not all, a yearly amount that could be set aside or paid in one go), say so and ask instead of guessing.

## Steps

1. `list_members` (payers must be members who have signed in), `list_categories` and `get_budget` to see what exists. Adds return what already exists with `created: false`, so a run can safely be repeated.
2. `add_categories`: parents first, then their children in a second call with `parentId`.
3. After the household approves the types, `add_lines` with `categoryId`, `name`, `direction` (`income` or `expense`), `lineType`, `payers` (whole-number percents adding to 100), `beneficiary` (`{ household: true }` unless the line belongs to a person) and `canBeCut: false`. A line's direction, payers and beneficiary can't be changed afterwards (`change_payers` changes who pays from a month).
4. `commit_amounts` with `fromMonth` beside `items`: `{ lineId, amount }` with `amount` a decimal string such as `"2200.00"`. It sets the amount from that month to December. When a line's amount differs between months, commit the first month's amount from that month, then commit the later amount from the later month for just that line (stacked commits): R2000 from January and R2200 from March is two commits. `"0"` ends a line.
5. Rows that are not flat across the year need a recipe: a known yearly rise or a pay re-entered by hand (menlo-yearly-change), higher or lower in the same months every year (menlo-seasonal-variation), amounts only in some months (menlo-event-line).

## Check

Call `get_budget` with the `categoryIds` you wrote and compare each line's twelve `months` with the workbook, to the cent. Call `get_totals` for the household and compare income, expenses and net. Report success only when every figure matches, and list what doesn't.
