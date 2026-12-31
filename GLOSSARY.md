# Menlo

Menlo is a household management app. This glossary holds the language of its domain, starting with budgeting and payments.

## Product

**Feature**:
An area of Menlo with its own subject, such as the household's money or its time, built end to end. Features are the verticals.
_Avoid_: Pillar, module

**Capability**:
Something any feature can use, such as lists or notifications. Capabilities are the horizontals.
_Avoid_: Pillar, module, shared feature

**Agent**:
An AI model with agency. It is given a goal and tools, and it decides for itself which tools to call, in what order and how often, reads what they return and corrects itself until it has a result. An agent is always an AI agent. A worker, a runner, a pipeline, a workflow or a feature that happens to call a model is not an agent, and neither is a single model call with a fixed prompt. The deterministic work, such as arithmetic and checks, is done by the agent's tools, so the model only interprets.
_Avoid_: Using "agent" as a name for a group of steps or classes, bot, assistant

**Household**:
The one group of people Menlo serves. Menlo holds a single household's data, so the household is implied: there is no household record, and nothing in the domain, database or API is scoped by one.
_Avoid_: Family account, tenant, workspace

**Household member**:
A person who has signed in to Menlo. Sign-in is limited by the Entra app registration, so Menlo keeps no member list of its own; on first sign-in it creates the member's `User` record. Every member sees the same household data.
_Avoid_: Account holder, customer

## Budgeting and payments

**Budget**:
A household's committed statement, for one calendar year, of what it expects to earn and spend.
_Avoid_: Budget file, spreadsheet

**Budget line**:
One thing the household earns or spends on, such as water or a salary. It has a planned amount for each month of the budget's year.
_Avoid_: Budget item (for the line as a whole), row

**Payer**:
The household member who pays for a budget line, or one of several who share it by percentage. The payer split shares the line's plan between personal views; the payments each member actually makes share its actual. Who pays changes by dated change.
_Avoid_: Owner, responsible person

**Personal view**:
One household member's cash flow: their payslip and other income, the share of budget lines they pay, and their own net. Its plan follows the payer split; its actuals follow the payments the member made or received.
_Avoid_: My sheet, user budget

**Household view**:
The sum of every personal view.
_Avoid_: Main sheet, consolidated view

**Payslip**:
A household member's planned pay, as budget lines that each have a payslip kind: earning, company contribution, deduction before tax, tax, or deduction after tax. Payslip lines are planned like any line, but payments don't land on them; their plan stands in as their actual.
_Avoid_: Salary sheet

**Deduction before tax**:
A payslip line taken from earnings before tax, such as a member's own pension contribution. It lowers taxable income.
_Avoid_: Pre-tax deduction

**Company contribution**:
A payslip line the employer pays on a member's behalf, such as an employer pension contribution. It is never paid to the member. It counts towards taxable income, unless the household says it isn't taxed.

**Taxable income**:
A payslip's earnings plus the company contributions that are taxed, minus deductions before tax. The payslip's page calls it taxable earnings.

**Package**:
The total cost of a member's job to the employer, for one payslip: the cash and the funds together. The latest typed package at or before a month counts for that month.
_Avoid_: CTC, salary, gross

**Fund**:
A company contribution that comes out of the package, as a percentage of it or a fixed amount.

**Cash**:
The earning that is left of the package once the funds are out.
_Avoid_: Basic salary

**Hourly rate**:
What a member is paid for an hour, for one payslip that has no package. The latest typed rate at or before a month counts for that month.
_Avoid_: Wage, tariff

**Hours**:
The hours that are paid in a month, for a payslip with an hourly rate. They count in the month the money comes in, not the one they were worked in. The pay of a month is its hours × the hourly rate.
_Avoid_: Timesheet, hours worked

**Known tax**:
The tax of a real payslip, with the month it is from, its taxable income and the member's top rate. The payslip's planned tax starts from it: the latest known tax at or before a month counts for that month.
_Avoid_: Tax table, tax estimate

**Top rate**:
The part of an extra R100 of taxable income that goes to tax. A payslip's planned tax changes by it when the taxable income differs from the known tax's.
_Avoid_: Tax bracket, marginal rate

**Percentage line**:
A budget line that plans a rate of what its base plans each month, from 0 to 100 with up to four decimals, rounded to the cent. It is worked out, so it takes no committed amounts, yearly changes, seasonal variations or conditional changes; a month can still be overridden. Clearing the percentage keeps what the line planned as typed amounts. A payslip's tax can be a percentage line whose base is the payslip's gross. An event line and net pay can't be one.
_Avoid_: Tax rate, calculated line

**Base**:
What a percentage line takes its rate of: another budget line, or a payslip's gross. A base can't be removed while a line follows it, and a line can't follow a base that follows it.

**Gross**:
A payslip's earnings lines added up for a month. A percentage line can take it as its base.

**Home loan**:
What the household owes the bank for its home, in a budget: what is owed at the end of a month, the months left and the interest rates, with the lines it is planned on. A budget has at most one. It works out its interest and capital lines, which take no typed amounts except an override.
_Avoid_: Bond, mortgage

**What is owed**:
What is left of the home loan to pay back at the end of a month, after that month's repayment.
_Avoid_: Outstanding balance, principal

**Repayment**:
The fixed monthly amount that pays off what is owed on the home loan over the months left, at the current interest rate: the interest and the capital together. It stays the same until a rate, or what is owed by something else than the repayment, changes.
_Avoid_: Instalment, premium

**Capital**:
The part of the home loan's repayment that is left after the interest. It lowers what is owed.

**Extra payment**:
What the household pays on the home loan above its repayment, on a budget line of its own. It lowers what is owed, and with it the next repayments.

**Withdrawal**:
Money the household draws from the home loan on a day. It raises what is owed, and with it the next repayments. It isn't income and isn't a payment.

**Net pay**:
A payslip's earnings minus its deductions and tax: what the employer pays into the bank. It is a budget line whose plan is worked out from the payslip, and the salary payment is recorded on it.
_Avoid_: Take-home pay, salary (for the amount paid in)

**Net**:
Income minus expenses for a view and period. It is positive for a surplus and negative for a deficit.
_Avoid_: Balance, leftover

**Expected Net**:
The net the household's month is heading for. Each line counts as its planned amount or what is recorded, whichever is larger, and a line marked Nothing this month counts as what is recorded. Unsorted payments use up what is left of their category's plan first, and only what goes over it counts. Unlike the net of the month, it is judged while the month is open. A member's Expected Net counts what they recorded themselves plus their share of what is still to come, so the members' add up to the household's.
_Avoid_: Forecast, projection, estimate

**Covered month**:
A month whose every day is in finished statements, for each account the household has imported. In a covered month, nothing recorded means nothing was paid.
_Avoid_: Complete month, closed month

**Insight**:
A conclusion about how the household is doing over time, worked out from the covered months, such as whether a year is on plan and why.
_Avoid_: Analytics, report, statistic

**Category**:
What a budget line is for, such as home, school or transport. Categories nest at most two deep, and budget lines sit in the lowest level.
_Avoid_: Worksheet, section

**Beneficiary**:
Who a budget line is for: a household member, or the household as a whole. It is a tag, not a level of grouping.
_Avoid_: Attribution, per-person category

**Rental unit**:
A part of the property that the household lets to a tenant.
_Avoid_: Flat, cottage

**Rental share**:
The percentage of a shared expense line that belongs to a rental unit. It changes by dated change.
_Avoid_: Attribution, attribution split

**Utility recovery**:
An income line of a rental unit: the money the household gets back for utilities a tenant used, recorded net, as received.
_Avoid_: Service provider share, rebate

**Rental view**:
A rental unit's income minus its rental shares of expenses, which is its rental profit.

**Tax year**:
The year March to February that tax is assessed on. It spans two budgets. The rental view reports a rental unit's rental profit for a tax year, from actuals for months that have passed and the plan for months to come, and projects a month in a year with no budget from the last budget's December plan.
_Avoid_: Financial year, fiscal year

**Baseline**:
A budget line's regular monthly amount, before any temporary variation.
_Avoid_: Default amount

**Dated change**:
A committed change to a budget line's baseline that applies from a given month onwards and never to earlier months. It can only start in the current month or later.
_Avoid_: Edit, fill forward, cascade

**Yearly change**:
A dated change that recurs in the same month every year, such as an annual rates increase. It moves the baseline and stays, unlike a seasonal variation. Copying a budget plans it again in the new year, with last year's amount or percentage until it is changed. A line that follows inflation doesn't carry its yearly changes.

**Follows inflation**:
Said of a budget line that goes up by inflation every January, when year copy makes the new year's budget, instead of by its own yearly changes. It is for a cost the household can only guess at.
_Avoid_: Indexed, escalates, linked to CPI

**Year copy**:
Creating next year's budget from this year's: the baseline carries every dated change applied, while actuals and overrides are left behind. The copy is planned from the moment it is made. It asks whether each trigger is realized, whether to keep each event line and which lines follow inflation.
_Avoid_: Clone, rollover

**Seasonal variation**:
A relative change to a budget line in the same months every year, expressed as a percentage or amount on top of the baseline. Outside those months the line returns to its baseline.

**Conditional change**:
A relative change to one or more budget lines that applies from a trigger's expected date onwards.

**Trigger**:
An expected household event with a date that may move, such as a tenant moving in. Moving the date moves every trigger effect tied to it, and the date can only be set to the current month or later. A trigger is still expected until it is realized.

**Trigger effect**:
What a trigger changes on a budget line from its date onwards: a conditional change to the amount, a change of who pays, or a rental unit's share of an expense line. A trigger with effects can't be removed until they are. A frozen month keeps what it had when an effect is added, removed or moved with its trigger, and where a dated change and a triggered one start in the same month, the triggered one wins.

**Realized trigger**:
A trigger whose expected event has actually happened. At year copy, a realized trigger's effects fold into the new baseline, payers and rental shares; a trigger not yet realized carries over, and a date already past moves to January.

**Not happened**:
Putting a realized trigger back to expected from the triggers page, with its name, month and effects as they were. It changes nothing in the plan, and it is refused in a budget of an earlier year. When next year's budget was copied with the trigger as happened, it is reversed there too: the trigger and its effects come back as expected, and what the trigger did to the January baseline, who pays and rental shares is taken out, unless the household has changed that since. The agent and the JSON API can't do it.

**Override**:
An amount typed over a budget line's calculated planned amount for one month. It is rare and always visible. It stays in place when the plan beneath it changes, and can only be set on the current month or later.

**Line type**:
How a budget line's actuals are judged against its plan: fixed, variable, provision or event.

**Judgement**:
How a budget line, a category or the net is doing against its plan: on plan, better than plan, worse than plan, or well worse than plan. Only recorded months count, and the current month shows only what is already certain, such as an expense already over. A judgement flags; it does not suggest.
_Avoid_: Status, health, score

**Fixed line**:
A budget line whose actual should match its planned amount every month, such as a levy. It is judged on its variance to date this year.

**Variable line**:
A budget line whose planned amount is a monthly allowance that actuals are expected to swing around, such as fuel. It is judged on its trend: its last three completed months of the year against their allowances, so one heavy month alone does not count. Under-spend does not carry into the next month.
_Avoid_: Envelope

**Provision**:
A budget line with an annual amount but unknown timing, judged on its year-to-date actuals against the annual amount. Because the timing is unknown, using it early is not worse than plan; only going over the annual amount is.
_Avoid_: Sinking fund, buffer

**Event line**:
A budget line with planned amounts only in known months, such as a yearly service. It is judged on its variance to date this year, so an event paid a month late nets out.
_Avoid_: One-off adjustment

**Commit**:
The owner's decision to make something part of the budget. The plan only changes by commit, never as a side effect of actuals. Saving a direct edit to a budget line commits it; a proposal is committed as a whole. A commit applies from the current month onwards.
_Avoid_: Accept, approve, realize

**Proposal**:
A named, uncommitted set of changes to the budget (event lines, dated changes, conditional changes, who pays, rental shares, percentages, triggers, or the removal of a change the plan has) that can be kept, switched on to see its effect, and later committed or dismissed. Dismissing a proposal deletes it. Two proposals that change the same thing can't be switched on together.
_Avoid_: Scenario, draft, plan

**Suggestion**:
A proposal the agent wrote, with the reason it was made: what it noticed and the figures behind it. It aims to keep every budget line on plan and every net at zero or above, as far as it can.
_Avoid_: Recommendation, reallocation, option set

**Finding**:
A fact the agent's rules pass found about a line, with the figures behind it, before it becomes a suggestion: a variable line over or under trend, a provision going over, a fixed line paid at a new amount, an event line missed.
_Avoid_: Alert, warning

**Dismissal memory**:
What the budget remembers of a suggestion a member dismissed: the line, what the agent noticed and how the line was doing. The agent doesn't make that suggestion again until the line is doing worse, and a new year starts without it.
_Avoid_: Drop memory, blocklist, mute

**Follow**:
A suggested change that moves a budget line's plan to what is actually being paid. Only expense lines are followed.

**Cut**:
A suggested change that plans a budget line below what is being paid, which only works if the household spends less. Only a line marked as one that can be cut is ever cut.
_Avoid_: Lock, minimum, earmark

**Planned amount**:
What the budget expects for a budget line in a given month: its baseline plus any seasonal variation and conditional changes, or its override if it has one. It is frozen once that month is in the past.
_Avoid_: Budgeted amount, estimate

**Frozen month**:
A month before the current month. Its planned amounts can no longer change.
_Avoid_: Closed month, locked month

**Actual**:
The sum of splits recorded against a budget line, or a category, in a given month. Expense and income payments raise it; refunds lower it. Payments can be recorded for any month, including frozen ones. A line with nothing recorded in a month takes its planned amount as its actual, unless an unsorted split in its category covers it.
_Avoid_: Spent amount, realized amount

**Payment**:
One recorded movement of money: a kind, a date, an amount, the one household member who made or received it, and an optional note, entered by hand or imported from a bank statement. Its amount is divided into one or more splits. Who a payment is for comes from the budget lines it is split onto.
_Avoid_: Spend, transaction (for the domain concept), expense entry

**Expense payment**:
A payment of money out, split onto expense lines.

**Income payment**:
A payment of money in, such as a salary or a utility recovery, split onto income lines.

**Refund**:
A payment of money back for an expense, split onto the expense lines it reverses. It lowers their actuals in the month it is recorded for.
_Avoid_: Negative payment, reversal

**Split**:
A part of a payment: an amount on one budget line, or on a lowest-level category when it is not yet sorted. A payment's splits add up to its amount, share its kind, and may sit in different categories. A split goes on the line for what the money was for, not for what was bought: fuel bought for a generator goes under electricity, not transport. Where no line fits, it stays unsorted in the right category.
_Avoid_: Allocation, line part

**Unsorted split**:
A split on a category instead of a budget line. It counts towards the category's actual but not towards any line's, and it may stay unsorted.
_Avoid_: Uncategorised payment, pending split

**Nothing this month**:
An R0 payment on one budget line's month, recording that nothing was paid or received, so its actual is R0 and its plan doesn't stand in. It is the only payment that may be R0.
_Avoid_: Skip, zero payment

**Receipt**:
One to three photos of a payment, such as a till slip, which the agent reads into a payment's details and splits for a household member to check. It is not a payment until it's saved. Saving it keeps its items as a purchase and deletes the photos, and discarding it deletes everything.
_Avoid_: Slip, scan, draft payment

**Purchase**:
What was bought with one payment: the shop, the date, the total, the discounts on the whole receipt and the purchased items, as they were when the receipt was saved. It adds up when the full prices less all discounts are the total. It doesn't change when its payment does, and it goes when its payment goes. A payment without one has items that aren't known.
_Avoid_: Basket, order, saved receipt

**Purchased item**:
One line of a purchase, as the shop printed it or as a member corrected it before saving: its text, the size found in the text, its full price, its own discount, and the budget line it landed on. What wasn't read stays empty. On a refund it was returned, and its price stays positive.
_Avoid_: Product, article, receipt line

**Product**:
Something the household buys, by the name it uses for it, such as "Tomatoes". A purchased item is sorted into at most one product, and shops may each print the same product differently.
_Avoid_: Article, item, brand

**Product group**:
Products that belong together, such as Vegetables or Cleaning. A product is in one group or in none. It has nothing to do with a budget category.
_Avoid_: Category, product type

**Spelling**:
How one shop prints one thing: a text without its sizes, at that shop, and the product it is. Menlo remembers it from a member's answer and sorts later items with it. A spelling can also say that the text isn't a product, such as a carrier bag.
_Avoid_: Alias, mapping, rule

**Statement**:
What one household member's FNB cheque account or credit card statement says happened over the days it covers, as rows read from its PDF. Only the rows are kept, never the PDF. It is finished when every row is decided. Until a row is confirmed it can be discarded, which deletes it for good, rows and all.
_Avoid_: Bank import, transaction file

**Covered month**:
A month that the finished statements of every account the household has imported include whole. Only then does a planned line with nothing recorded count as planned, but not found.

**Story**:
One thing Insights tells the household about a year, in simple sentences or in the words of the model, such as a cost that rose faster than inflation or a line that is on plan. It has an effect in rand, and is worth thinking about, something to keep an eye on, or going well. What is found about one category is one story. A member can put a story away for everyone, until its effect is more than a fifth larger.
_Avoid_: Alert, notification, advice

**Menlo noticed**:
The label of a story that the model found by connecting what the rules found about different things. It has no effect in rand.
_Avoid_: AI insight, prediction

**Statement row**:
One line of a statement: its date, description and amount, and whether money came in or went out. On a cheque account it also has the balance after it, which should follow from the row before. A row Menlo couldn't read is kept as its text only. A member decides each row: it becomes a payment, it is the same as one typed in by hand, or it is not a payment. For a merchant the household hasn't decided about before, the agent may suggest a line, which counts only once a member confirms it. A row that another statement already brought in is set aside.
_Avoid_: Transaction, entry, payment

**Merchant key**:
A row's or note's description with its case, digits and punctuation taken away, so that the same shop reads the same on every statement. What was decided for a merchant is proposed for its next row.
_Avoid_: Vendor, payee

**Variance**:
The difference between the actual and the planned amount for a budget line in a month.
_Avoid_: Over-budget amount, delta

## Global variables

**Global variable**:
A figure from outside the household that any feature can use, such as the interest rate. It has a value from a date until its next value starts, and one value for a date. What a value means for a budget or a loan is up to the feature that asks for it.
_Avoid_: Setting, constant, parameter

**Interest rate**:
The percentage the bank charges on the home loan. It is never below 0.
_Avoid_: Prime, repo rate

**Inflation rate**:
The percentage prices went up by in a year. It is below 0 when prices went down.
_Avoid_: CPI, escalation

**Salary increase**:
For each member, the months of the year in which their salary goes up, and the percentage of each. A member can have more than one, or none.
_Avoid_: Raise, yearly change
