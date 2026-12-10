---
name: menlo-rental-unit
description: Models a rental unit in Menlo, with rent and utility recovery as the unit's income lines and the unit's share of shared costs (bond interest, rates, insurance, repairs) as rental shares, through the Menlo connector. Use it whenever a workbook has a flat, cottage, room or property let to a tenant, rental income, or costs apportioned between the household and a rental, even if the user only says "the tenant pays R9000 a month".
---

# Rental units

A **rental unit** is a part of the property let to a tenant. It has income (rent, utility recovery) and a share of some of the household's costs. `get_totals` with `rentalUnitId` reports its income, expenses and profit for each month.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is frozen. Rental units belong to the household, not to a year.

## What a workbook row becomes

- **Rent** and **utility recovery** (what the tenant pays back for electricity, water and the like): income lines tied to the unit with `rentalUnitId`. Payers are the member who receives the money.
- **A utility the tenant uses**: the household's expense line keeps the **whole bill**; the tenant's payment comes in as a separate utility recovery income line. Don't reduce the expense by what is recovered.
- **A cost apportioned the way tax law allows** (bond interest, rates, insurance, repairs on the shared property): the household's expense line stays whole, and the unit gets a **rental share** of it, a percentage, from a month.
- A rental share is only a percentage (0 to 100), never a rand amount. Units that share one line can't total more than 100%.
- A rental share that changes when the unit is let is a trigger effect: see menlo-trigger.

## Steps

1. `list_rental_units`, then `add_rental_units` with `{ name }` for a unit that is missing (the answer's `id` is the unit id).
2. For each income row: `add_lines` with `direction: "income"`, `lineType` (usually `fixed`), `rentalUnitId`, payers and `beneficiary: { household: true }` (see menlo-categories-and-lines), then `commit_amounts`.
3. For each shared cost: make and fill the expense line as usual, then `set_rental_shares` with `{ lineId, rentalUnitId, percent, fromMonth }`. Use `fromMonth: 1` for the share that applies all year; add another item with a later `fromMonth` where the percentage changes (0 ends it). It changes no amount.
4. A `rentalUnitId` on an expense line, or a share on an income line, is refused. A payslip line can't be tied to a unit.

## Check

`get_totals` with `rentalUnitId`: for every month, the unit's income is its rent plus utility recovery, its expenses are the shared percentages of the costs, and profit is the difference; compare to the workbook's rental figures. The household's totals still carry the whole expense lines. `get_budget` shows nothing about shares on the line that `get_totals` doesn't confirm: check the totals.
