---
name: menlo-trigger
description: Models states that depend on something happening, such as a rental unit being let, a new job or a loan paid off, as Menlo triggers with their three effects (an amount change, a new who-pays split, a new rental share), through the Menlo connector. Use it whenever a workbook has a scenario switch, a "from when it is let" column, or amounts, payers or rental shares that change when an event happens, even if the user only says "once the cottage is let this goes up".
---

# Triggers and their effects

A **trigger** is something expected to happen in a month. A line can follow it in three ways, called **effects**. Every effect starts in the trigger's month and moves when the trigger moves.

| Effect | What changes from the trigger's month | Tool |
| --- | --- | --- |
| Amount change | The line's amount rises or falls by a percentage or rand amount | `add_conditional_changes` |
| Who-pays split | Who pays the line, as a whole new split | `add_triggered_payers` |
| Rental share | A rental unit's percentage of an expense line | `add_triggered_rental_shares` |

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A trigger's month can't be before the current month, and months before it keep what they had.

## What a workbook row becomes

- A condition in the workbook ("let from September", a state that switches amounts, payers or shares): one trigger, named for what happens, with the month it is expected.
- Each amount, payer or share that differs once it has happened: an effect on that line, from the trigger. The baseline stays the amount before it happens.
- A rise that happens in a set month every year, with no event behind it: a yearly change (menlo-yearly-change). A fixed month with no trigger: not a trigger at all.

## Steps

1. `list_triggers`, then `add_triggers` with `{ name, expectedMonth }` (1 to 12). A name that exists in the same month answers `created: false`; in another month it is refused. The answer's `id` is the trigger id.
2. Make the lines and commit their baseline amounts first (menlo-categories-and-lines, menlo-who-pays, menlo-rental-unit).
3. Amount change: `add_conditional_changes` with `{ lineId, triggerId, percent }` or `{ lineId, triggerId, amount }` (exactly one; a decimal string in rands, negative for a fall). Work out the percent or amount from the workbook (new minus old, or new divided by old minus one) so the months from the trigger's month equal the workbook to the cent. An event line takes none, and neither does a payslip tax line with a rate.
4. Who pays: `add_triggered_payers` with `{ lineId, triggerId, payers: [{ userId, percent }] }`: the whole split from the trigger's month, percents adding to 100. It changes no amount.
5. Rental share: `add_triggered_rental_shares` with `{ lineId, triggerId, rentalUnitId, percent }` on an expense line. Shares of one line can't total more than 100% in any month.
6. Move a trigger with `change_triggers` (`{ triggerId, expectedMonth }`): every line that follows it recalculates from the current month. Mark it with `realize_triggers` once it has happened.
7. Remove an effect with `remove_conditional_changes`, `remove_triggered_payers` or `remove_triggered_rental_shares`, using the ids in the line's `conditionalChanges`, `triggeredPayers` and `triggeredRentalShares` in `get_budget`. `remove_triggers` is refused with `Budget.TriggerHasEffects` until all effects are gone, so remove them in an earlier call.

## Year copy

When a budget is copied to the next year, a trigger that has happened makes its effects permanent and doesn't carry. A trigger still expected carries with its effects. So only mark a trigger as happened when it did.

## Check

`get_budget`: the trigger is in `triggers` with its month, each line lists its effects, the months before the trigger's month show the baseline and the months from it show the effect. `get_totals` for the members and the rental unit must show the new split and share from that month. Compare every month with the workbook.
