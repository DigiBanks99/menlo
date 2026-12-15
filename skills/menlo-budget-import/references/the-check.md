# The check

You report success only when Menlo equals the workbook. The check is arithmetic, not a feeling: build the workbook's figures first, then read Menlo, then compare month by month.

## What the workbook says

Write down, from the workbook's cached values, one table per scope with twelve months each:

- every line you wrote (its row's values), in Menlo's direction;
- each member's income, expenses and net, as Menlo counts them: income is net pay plus the income lines that are not on the payslip; expenses are the expense lines the member pays, **not** the payslip's tax and deductions (they are inside net pay). A member's net is the workbook's savings row for them;
- the household's income, expenses and net: the members' together. Its net is the workbook's household savings row;
- each rental unit's income, and its expenses: the unit's percent of each shared cost, in the months the share applies;
- each payslip's net pay and tax.

## What Menlo says

`get_budget` is verbose: call it with `categoryIds` for a few categories at a time, not once for everything, and keep only each line's `name` and `months`. Its `payers` can read null for a line whose payers were set when it was made, and it doesn't show a line's beneficiary, rental unit or shares: check those through the totals. `get_totals` with `memberId` for each member, with `household: true`, and with `rentalUnitId` for each unit. `list_payslips` gives net pay and each payslip line's kind and `percentage`.

## Compare

- **Every line**, every month, to the cent. An event line's empty months are 0.
- **Net pay**, each member's, the household's and each rental unit's totals, every month, to the cent, apart from the tax allowance below.
- **Tax** within 0.05% of the workbook's tax in each month, because a percentage is rounded to four decimals. A total that includes tax may therefore differ from the workbook by up to 0.05% of that month's tax; every other figure is exact.

A figure that is off by a cent from rounding a percent (menlo-yearly-change) is still a difference: say so. Anything else that differs, even by a cent, fails the check; don't explain a difference away.

## When it fails

Find what differs (which line, which months, what the workbook says and what Menlo says) and say it to the CFO in one short list. Then delete the budget and run the import again; don't patch it.

Common causes: a payslip row on the wrong side of net pay; a payer that didn't change from the month the trigger happens; a rental share that starts in the wrong month; a typed amount in a month a percentage didn't reproduce; a row imported that rolls up others; a hand-typed extra in a formula that wasn't written.
