---
name: menlo-event-line
description: Models costs that fall only in fixed months, such as car services, licence renewals, annual fees and quarterly activities, as Menlo event lines with an amount in each chosen month, through the Menlo connector. Use it whenever a workbook row has amounts in only some months and nothing in the rest, even if the user just says "the car service is in March and September".
---

# Event lines

An **event line** has an amount only in the months chosen for it; every other month is R0. Its amounts are absolute (the amount paid that month), not changes to a baseline.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is frozen and can't be set.

## What a workbook row becomes

- Amounts in only a few fixed months and R0 or blank elsewhere (a service in March and September, a licence in November, a quarterly activity in January, April, July and October): an **event line**, whatever the amounts are in each month.
- A row with a normal amount every month that is higher or lower in some months is not an event line: see menlo-seasonal-variation.
- A yearly amount paid in one month that the household sets aside a bit each month is a `provision`, not an event. When you can't tell which it is, ask (see menlo-categories-and-lines).

## Steps

1. `add_lines` with `lineType: "event"` (category, name, direction, payers, beneficiary and `canBeCut: false` as in menlo-categories-and-lines). Amounts aren't set here.
2. `set_event_amounts` with `{ lineId, month, amount }`, one item per month that has an amount; `amount` is a decimal string and is not below zero. Setting a month again replaces it.
3. Don't use `commit_amounts`, `add_seasonal_variations` or `add_conditional_changes` on an event line: each is refused.
4. To correct a month, `set_event_amounts` again; to empty one, `remove_event_amounts` with `{ lineId, month }` (a month with no amount is refused).

## Check

`get_budget` for the line: the months you set show their amounts, every other month is 0, and the line's total equals the workbook's. An `isError` result or a refused item means a month was not saved: report it instead of carrying on.
