---
name: menlo-payslip
description: Builds a member's payslip in Menlo from a workbook payslip sheet through the Menlo connector, with its earnings, company contributions, deductions, tax as a percentage of gross pay, and the net pay Menlo works out. Use it whenever a workbook has a payslip, salary sheet, gross-to-net calculation or an estimated tax, even if the user only says "add my salary" or "set up Sam's pay".
---

# Payslips

A **payslip** belongs to one member and holds lines of five kinds. Menlo works out the net pay line from them, so net pay is never typed in: it is earnings, less deductions before tax, less tax, less deductions after tax. Company contributions don't change it. A member's income in `get_totals` is their net pay.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). A month before the current month is frozen.

## What each payslip row becomes

| Workbook row | `payslipKind` | `direction` of its line |
| --- | --- | --- |
| Basic salary, bonus, allowances, other earnings | `earning` | income |
| Employer's contribution to pension or medical aid | `companyContribution` | income |
| Employee pension or retirement annuity taken before tax | `deductionBeforeTax` | expense |
| Income tax (PAYE) or the tax estimate | `tax` | expense |
| Deductions taken after tax (loan, union, medical aid the employee pays) | `deductionAfterTax` | expense |
| **Net pay** | not written: Menlo makes it with the payslip | |

A net pay row is a roll-up: don't import it, use it to check. Payers of every payslip line: the owner at 100%, beneficiary the owner (`{ memberId }`). The sheet's member is the owner (see menlo-who-pays).

## Steps

1. `list_members` for the owner's `userId`.
2. `add_payslips` with `{ ownerId, name }`. The answer's `id` is the payslip id. It also makes the line `<name> net pay`, with the other payslips' net pay unless you pass `categoryId` (a lowest-level category); the budget's first payslip goes in the root category "Payslips". Don't commit amounts to the net pay line.
3. `add_categories` if needed (a category for the payslip's lines, such as the payslip's name), then `add_lines` for every payslip row with the direction above and `lineType: "fixed"` (see menlo-categories-and-lines).
4. `change_lines` with `{ lineId, payslipId, payslipKind }` for each line.
5. `commit_amounts` for every line except the tax line when it will follow a percentage. For an amount that changes from a month (pay after a raise, re-entered once known), commit from January then again from the month of the change (see menlo-yearly-change).
6. **Tax as a percentage of gross.** When the workbook's tax is a percentage of pay, or you can derive one (tax divided by gross, as a percent), `change_lines` with `{ lineId, percentage: { rate, basePayslipId } }` where `rate` is a **number** from 0 to 100 with up to four decimals (`21.5`, not a string) and `basePayslipId` is the payslip's own id (its gross is what its earnings lines plan). Do it after the earnings are committed. The tax line then plans rate times gross each month and Menlo recalculates it, and net pay, whenever an earnings line changes. The line then takes no commits, yearly changes or seasonal variations (they are refused). `percentage: null` clears it: the line keeps what it planned as typed amounts and takes commits again. `set_overrides` still replaces one month.
7. When the workbook's tax is just typed amounts with no percentage behind them, commit them as amounts instead.

## Check

`list_payslips` shows each line with its `kind` and `percentage` (`{ rate, basePayslipId, baseName }` for a line that follows its payslip's gross), and `netPay.months`. Compare net pay to the workbook's net pay in every month; tax must be within 0.05% of the workbook's. `get_totals` with `memberId`: the member's income includes the net pay. If the workbook's tax doesn't follow one flat rate (tax bands), the derived percentage won't match every month: say what differs instead of reporting success.
