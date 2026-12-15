---
name: menlo-yearly-change
description: Decides between a Menlo yearly change (an amount that rises every year at a known rate, such as +7% from July) and dated amounts typed in by hand (such as pay re-entered once an increase is known), and writes it through the Menlo connector. Use it whenever a workbook row steps up or down part-way through the year, or has an escalation rate, increase percentage or "new amount from March", even if the user only says "this goes up 7% in July".
---

# Yearly change or dated amount

A row whose amount changes part-way through the year is one of two things. Pick by asking what the workbook knows.

| The workbook has | Menlo models it as | Why |
| --- | --- | --- |
| A rate or fixed rise that applies every year (an escalation % cell, a formula like `=previous * 1.07`) | **Yearly change**: `add_yearly_changes` | Menlo keeps the rate, so next year's copy of the budget applies it again |
| Amounts someone typed in once they were known (pay after an increase, a new quote) | **Dated amounts**: stacked `commit_amounts` | It is a fact for this year, not a rule that repeats |

When it is unclear which one the row is, ask. A wrong guess either repeats a rise next year that won't happen, or loses a rise that would.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is frozen. The line itself is made with `add_lines` (see menlo-categories-and-lines).

## Yearly change steps

1. Commit the amount **before** the rise, from the first month it applies: `commit_amounts` with `fromMonth` and `{ lineId, amount }`.
2. `add_yearly_changes` with `{ lineId, fromMonth, percent }` (`10` is +10%) or `{ lineId, fromMonth, amount }` (a decimal string in rands; negative for a fall). Give exactly one of `percent` and `amount`. It applies from that month to December. A different rate or month stacks on the line.
3. Remove a wrong one with `remove_yearly_changes` using the id from the line's `yearlyChanges` in `get_budget`.

## Dated amount steps

1. `commit_amounts` with `fromMonth` 1 (or the first month) and the first amount for the lines.
2. `commit_amounts` again with `fromMonth` set to the month of the change and only that line, with the new amount. Later commits stack on earlier ones; each applies from its month onwards.

## Notes

- Income from pay is usually a dated amount: the new pay is re-entered once known. A payslip's tax is neither: it follows pay (see menlo-payslip). A line with a percentage (a tax line at a percentage of gross, or any line that follows another line) takes no commits or yearly changes: change or clear its percentage first.
- When the rise waits for something to happen (a job starts, a unit is let) it is a trigger effect: see menlo-trigger.
- Menlo rounds each month to the cent. A percentage on an amount that gives half-cents can differ from the workbook by a cent; compare, and if it does, tell the user rather than switching models silently.

## Check

`get_budget` for the line: months before `fromMonth` show the old amount, `fromMonth` to December the new one, and a yearly change appears in `yearlyChanges` with its rate. Every month must equal the workbook, to the cent.
