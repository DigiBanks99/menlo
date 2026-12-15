# Reading the workbook

Read every sheet, the cached values and the formulas. In Excel use the cell values and `Range.Formula`; in code, read the workbook twice (values, then formulas).

## Sort the sheets

| A sheet that | Is | What you do |
| --- | --- | --- |
| Adds up the other sheets for each month (earnings, expenses, savings, a running balance) | A roll-up | Don't import it. Use it for the check |
| Belongs to a member and has a gross-to-net block (salary, bonus, tax, deductions, take-home) and expense rows | A member's sheet | The pay block is a payslip (menlo-payslip); each expense row is a line paid by that member |
| Breaks one row of a member's sheet into detail (groceries into shops, school fees into children, a gift list) | A detail sheet | A row there that is for one child is a line for that child (menlo-beneficiary); the sheet's total row is a roll-up; ask the CFO at which level to write the rest |
| Holds rates, salaries, a year, a percentage for tax or a share | Variables | They explain formulas. Don't import them as lines |
| Describes a property, its rent, its renovation costs and a share percentage | A property sheet | The rental unit (menlo-rental-unit), and the costs it shares |

Sheets are often in another language. Keep the workbook's own words for line names, so the CFO recognises them.

## Sort the rows

For every row of a member's sheet, find out which of these it is by reading its formula:

- **A roll-up**: `=SUM(...)` of rows above or below, `=B3+B4`, a savings row (earnings less expenses). Leave it out.
- **A pointer to a detail sheet** (`=Klere!B3`): the detail is the truth. If the detail has a row per child, write a line per child. If the row adds a typed amount to the pointer (`=Klere!G3+2000`), the extra is a line of its own: ask the CFO what it is.
- **A pointer to a calculation sheet** (a house sheet that works out a bond payment, a cost that rises with a rate): the cached value is what you write; the rate behind it may be a yearly change.
- **A row that is zero when something is switched on** (`=IF(Sheet!B10=0, Sheet!B17, 0)`), with a matching row on another member's sheet that is zero until it is switched on (`=IF(Sheet!B10>0, ...)`): that is one cost that someone else pays once the switch is on. It is one line whose payers change, tied to a trigger (menlo-trigger), not two lines.
- **A typed number** with the same number in each month: a fixed line. Typed numbers that differ month by month: variable, or an event line when most months are empty.
- **A row that follows pay**, such as a tithe or tax as a percentage of net or gross: if it is a percentage of the payslip's gross, it is the payslip's tax line, with a percentage of the payslip's gross. If it is a percentage of another line, such as a tithe of net pay or of a salary line, give that line a percentage with that line as its base (menlo-categories-and-lines); otherwise it is typed amounts.

Find the switch: a cell or row that is 0 for some months and a positive number from one month. Its first positive month is the trigger's month. Everything that reads it changes when it is switched on: amounts, who pays, a share of a cost.

## Things to ask the CFO about

- A person's name on a sheet that is not a member's name.
- Who pays for a row that no member's sheet carries.
- Whether a row of a detail sheet is a line of its own or only the breakdown of the row above it.
- A hand-typed extra in a formula.
- Which costs the tenant's unit shares, and in what percent, and which income is what the tenant pays back.
- Which pay rows are earnings, and which are deducted from pay.
