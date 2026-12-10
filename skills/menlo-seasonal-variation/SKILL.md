---
name: menlo-seasonal-variation
description: Models a Menlo budget line that is higher or lower than its usual monthly amount in the same months every year, such as winter electricity or December spending, as a seasonal variation, through the Menlo connector. Use it whenever a workbook row has a normal monthly figure that deviates in particular months and that pattern repeats each year, even if the user only says "electricity is more in winter".
---

# Seasonal variations

A **seasonal variation** raises or lowers a line's amount in chosen months only, by a percentage or a rand amount. It is relative to what the line would plan anyway and it recurs every year, so a later change to the monthly amount moves the seasonal months too.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is left alone by a variation, and an item whose months are all before it is refused.

## What a workbook row becomes

- A normal monthly amount that is higher or lower in some months, every year (electricity in June to August, extra spending in December): a baseline plus a **seasonal variation**.
- Amounts in only some months and R0 elsewhere: not a variation, that is an event line (menlo-event-line).
- A one-off step that stays for the rest of the year (a rise from July): a yearly change or a dated amount (menlo-yearly-change).

## Steps

1. Make the line (`add_lines`, see menlo-categories-and-lines) and commit its **normal** monthly amount with `commit_amounts`.
2. `add_seasonal_variations` with `{ lineId, months, percent }` or `{ lineId, months, amount }`. `months` are numbers 1 to 12, none twice. Give exactly one of `percent` (`25` is +25%, not below -100) or `amount` (a decimal string in rands, added to the month; negative for a fall).
3. Choose `percent` when the workbook shows a percentage or all seasonal months differ from the normal one by the same ratio; choose `amount` when they differ by the same rand figure. When the seasonal months have different uplifts, use one variation per group of months with the same uplift: they stack.
4. The same months at the same rate on the same line answer `created: false` (nothing duplicated). Remove a wrong one with `remove_seasonal_variations` using the id from the line's `seasonalVariations`.

## Check

`get_budget` for the line: ordinary months show the normal amount, seasonal months the uplifted one, and the variation appears in `seasonalVariations`. Every month must equal the workbook to the cent; if rounding differs by a cent, say so.
