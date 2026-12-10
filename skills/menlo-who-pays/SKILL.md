---
name: menlo-who-pays
description: Sets who pays for a Menlo budget line, including costs shared between members and a split that changes from a month, through the Menlo connector. Use it whenever a workbook row sits on one member's sheet or column, is shared 50/50 or any other split, or someone starts or stops paying part-way through the year, even if the user only says "she pays this one" or "split it half and half".
---

# Who pays

A line's **payers** are the members who pay for it, with whole-number percents that add up to 100. They decide whose totals the amount counts in. A payer is a member who has signed in to Menlo; a child or anyone else who doesn't sign in is a beneficiary instead (see menlo-beneficiary). A category is never a member: the member is the line's payer.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is frozen.

## What a workbook row becomes

- A row on one member's sheet, or paid from one member's account: that member at 100%.
- A row shared by two members: two payers, such as 50 and 50, or 60 and 40 when the workbook says so. The percents must add up to exactly 100.
- A row the workbook has no payer for: ask who pays. Don't pick a member.
- A payer who hasn't signed in is refused (`Budget.PayerNotAMember`). Say so and ask the member to sign in to Menlo in the browser; don't substitute someone else.

## Steps

1. `list_members` gives each member's `userId` and name. Match workbook names to members and ask when a name doesn't match one.
2. Give the payers when the line is made: `add_lines` with `payers: [{ userId, percent }]`.
3. When the workbook changes who pays from a month (one member takes over a cost in July): `change_payers` with `{ lineId, fromMonth, payers }`. The payers are the **whole** split from that month, so repeat anyone who keeps paying. Earlier months keep their payers, it changes no amount, and the same line can be in the list again for a later month.
4. When the change waits for something to happen (the rental unit is let, a job starts), it is an effect of a trigger instead: see menlo-trigger.

## Check

`get_totals` with `memberId` for each member: their expenses in each month must equal the amounts of the lines they pay (their share of shared lines), and a split's months must change at `fromMonth`, not before. `get_budget` shows a line's current payers.
