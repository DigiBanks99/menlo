# Statements

A statement is one member's FNB cheque account or credit card statement, uploaded as a PDF and read into rows (see the [glossary](../../GLOSSARY.md)). Its rows become payments only when a member confirms them. The reader, handlers and options are in `src/api/Menlo.Api/Statements/`, the pages in `src/api/Menlo.Api/Ui/Statements/`, and the aggregate is `Menlo.Lib.Statements.Entities.Statement`.

## The pages

Every signed-in member can use every page. They answer `404` while `Features:Budget` is off. The budget rail's Payments section links to them: it has **Import a statement**, the statements that still have rows to decide, and **Planned, but not found**. The Budgets navigation count adds those statements to the receipts waiting, and [Home](app-shell.md#homes-tasks) lists each as a task (`StatementHandlers.ListUnfinishedAsync`).

| Address                                                     | Does                                                                                                   |
| ----------------------------------------------------------- | ------------------------------------------------------------------------------------------------------ |
| `GET /statements`                                           | Shows the upload form and the statements, newest first.                                                |
| `POST /statements` (`multipart/form-data`: `statement`, `memberId`) | Reads the PDF, saves its rows and goes to the statement's page. Answers `422` with the form when it is refused. |
| `GET /statements/not-found?year=&view=`                     | The planned lines with no payment, in the months the statements cover. `view` is where Close goes back to. |
| `GET /statements/{id}?show=`                                | The review: the member, the account, the days covered, and the rows still to decide with what each is proposed to be. `show` picks the rows that need a member (`attention`) or the decided ones (`decided`) instead. An unknown statement goes to the list with a message. |
| `POST /statements/{id}/period` (`firstDay`, `lastDay`)      | Sets the days covered when they couldn't be read. Answers `422` with the form when they make no sense. |
| `GET /statements/{id}/rows/{position}`                      | One row of the review.                                                                                 |
| `GET /statements/{id}/rows/{position}/form`                 | The row's form: what it is, its kind, splits, match and note. `POST` answers with the form after a change to it, and saves nothing. |
| `POST /statements/{id}/rows/{position}`                     | Saves what the member chose for a row, and answers with the row. `422` when the choice breaks a payment rule. |
| `POST /statements/{id}/rows/{position}/seen`                | Marks an unread row as seen.                                                                           |
| `GET /statements/{id}/suggestions?version=&token=&waiting=`  | The rows in `waiting` that have a suggested line since, and the bar, to swap into the page. 204 when nothing is new. |
| `POST /statements/{id}/confirm`                             | Records every row that is ready, in one save.                                                          |
| `POST /statements/{id}/discard`                             | Deletes the statement and its rows for good, and goes to the list. Refused once a row is confirmed.    |

An upload is refused, and leaves nothing behind, when:

- no file is chosen, or it is larger than 10 MB
- no member is chosen
- it isn't a PDF that can be opened
- it is locked and none of the passwords opens it, or no password is set up
- its table has the headings of neither layout, or no rows

## Privacy

- The PDF is read straight from the request body and stays in memory (`StatementUpload`). It is never written to disk or to the database.
- Masked card numbers are taken out of descriptions and unread rows before anything is saved.
- Passwords are never logged. When PdfPig can't unlock or read a file, its exception is logged in full, and it can quote descriptions and amounts. Nothing else logs them.
- The rows are in the database, and so in its backups.

## Passwords

`Menlo:Statements:Passwords` is a list, usually one password per member. Each is tried in turn, and blank ones are ignored. The password that opens a file doesn't decide whose statement it is: the member chosen on the form does. An unlocked PDF needs none.

In production they come from the `STATEMENT_PASSWORD_1` and `STATEMENT_PASSWORD_2` secrets (see [Deployment](../../deployment/README.md)). In development they are user secrets of the API:

```sh
dotnet user-secrets set "Menlo:Statements:Passwords:0" "<password>" --project src/api/Menlo.Api
```

## How a statement is read

`StatementPdf` opens the PDF with PdfPig and groups the words of each page into lines, with their positions. `StatementTable` turns the lines into rows, and `StatementPeriodFinder` finds the days covered.

**The layout** comes from the table's headings:

- A cheque account has Date, Description (or Details, or Transaction), Amount and Balance on one line.
- A credit card has Tran Date, Transaction Details, Straight Facility and Budget Facility, stacked over more than one line.

**The table** runs from its headings to its last dated line. On a page that doesn't repeat the headings it starts at the first dated line. Lines that sit right against the table belong to it. Every line in it becomes a row or an unread row, except repeated headings, page numbers, opening and closing balances, balances brought or carried forward, turnover and totals. On a credit card the lines with a card's number, a card's total and the foreign amount of the purchase above are left out too.

**A row** starts with a day and month:

- Figures belong to the column whose heading ends nearest to where they end. On a cheque account the amount is the figure before the balance, and a figure after the balance is left out: it is a charge that gets its own row later. On a credit card the amount is the last figure, under Straight Facility.
- An amount may have a comma or a space between thousands. A space counts only when it is narrow, so a number at the end of a description stays in the description.
- `Cr` after an amount marks money in. On a cheque account a balance without `Cr` is overdrawn. On a credit card an amount marked `Dr`, or under Budget Facility, makes an unread row.
- The date is the day of the purchase when it is printed after the posting date or after a masked card number. Otherwise it is the posting date.

Anything else in the table, such as a line with no date or an amount of zero, is an unread row: its text, with no date or amount.

**The days covered** come from a range of two full dates on a line that says "period" or, when no line does, from the only range on the statement. Otherwise the statement's page asks for them, and shows each row's day and month without a year until it has them. A row takes the year that puts it inside the period, or nearest to it. The days can be set only once.

**The balance** on a cheque account is checked row by row (`StatementRow`). When it moves by the row's amount, the way it moved decides whether money came in or went out. When it doesn't, or the `Cr` mark says otherwise, the row is marked "Balance doesn't follow": a row may be missing there.

## Reviewing the rows

`StatementReviewer` works out what each undecided row is every time the statement is shown. A member's saved choice stands. Otherwise the first of these that fits is proposed:

1. **Same as a payment typed in by hand** (one saved from a receipt counts): the same amount and direction, at most 3 days apart, whichever member it is on, and not linked to another row. A payment stands for one row, and the closest pair goes first. When several payments fit, all are shown, closest date first, and none is picked.
2. **Not a payment, between your own accounts**: a row of another account of the household (another member's, or the other layout) has the same amount in the other direction, at most 3 days apart.
3. **Same as last time**: what the latest confirmed row of the merchant in the same direction was, "Not a payment" included, or else the latest payment noted with the merchant's name in the row's year or the year before. A line is followed to its copy in the row's year, and an unsorted category to the one with the same name and parent. A choice with several splits leaves the line empty, because its amounts won't fit.
4. **Suggested**: for a merchant with none of the above, the line the agent suggests (see [Suggested lines](#suggested-lines)).
5. **A payment with no line yet**: money out is an expense payment, money in is an income payment on a cheque account and a refund on a credit card.

A merchant is known by its `MerchantKey`: the description in lower case, without digits and punctuation. The payment's member is the statement's, and its note is the description unless the member changes it.

The lines offered are those that take payments, so a salary goes on its payslip's net pay line. A row dated in a year with no budget says so and waits until there is one. Above the list the page says which years have no budget, or a budget with no lines that suit the rows, and links to them.

**Rows imported before** are set aside as `AlreadyImported` when a statement is uploaded, or when its days are set. They are counted, not listed. Rows are alike when their date, direction, amount and merchant agree. They are compared with the member's other statements of the same layout whose days overlap: if one of those holds two alike and this one holds three, one is offered. Discarding a statement offers the rows it had set aside on others again, unless another statement still holds them. A row stays decided when its payment is removed.

## Suggested lines

`StatementSuggestionWorker` asks the chat model for a line for each new merchant, in the background. The review shows straight away, says "Looking for likely lines" while the agent works, and can be used and confirmed meanwhile.

- Each merchant on a statement is asked about once, however many rows it has, and at most 20 in one call (`IMerchantMapper`, see [AI services](ai-services.md#the-merchant-mapper)). A row keeps whether it was asked about (`WasAskedAbout`) and the line suggested (`SuggestedLineId`).
- Only descriptions and the names of lines and categories go to the model. Money out and refunds are offered expense lines, and income is offered income lines, always lines that take payments. When the model isn't sure the line stays empty.
- A suggested line shows in the row's picker with a "Suggested" badge, and Confirm counts them: "Record 41 payments, including 6 suggested lines". Choosing or saving a line takes the badge away. A suggestion never replaces what a member chose, and once it is confirmed it is what the merchant's last row was.
- Suggestions don't move the statement's version, so they never refuse a save. The page asks for new ones (`GET /statements/{id}/suggestions`) on each `count` event of the [events stream](receipts-api.md#the-events-stream), naming the rows it shows without a line, and every 10 seconds while the agent works. What the member does goes first: the search gives way to it (`hx-sync` with `abort`), so a press is never lost to an answer that replaces the button. The answer is a 204 when the page already shows it all. A row that is open in its form is left alone.
- The statement keeps where the agent is (`Suggestions`): `Waiting`, `Done` or `Failed`. With the model down, or a budget with no lines to offer, it stays waiting and is tried again. A call that runs out of time (`Menlo:AI:MappingTimeout`) is tried once more, and the second time in a row ends in `Failed`: the page says so, and the lines stay empty.

| Key                                       | Default  | Meaning                                                                       |
| ----------------------------------------- | -------- | ----------------------------------------------------------------------------- |
| `Menlo:Statements:Suggesting:PollInterval`  | 5 s      | How long to wait before looking again when no statement needs suggestions     |
| `Menlo:Statements:Suggesting:RetryInterval` | 1 minute | How long to wait after the model was down, or the budget had no lines to offer |

## Confirming

**Confirm** says what it will do, such as "Record 41 payments, match 3, leave out 2", and does it in one save through the rules of a typed payment (`PaymentHandlers`). When a row breaks a rule nothing is recorded, and the row says why. A payment on the home loan's lines [plans the loan again](../explanations/budget-domain.md#the-home-loan), and the message then says the new repayment. The possible-duplicate check is skipped, because the review has shown the matches. A match changes nothing on the typed payment: only the row keeps the link.

Rows with no line stay, and the statement is finished when no row is undecided. An unread row is decided once a member marks it as seen.

A `Statement` has a version that moves with every change. A save carries the version its page was showing, and Confirm a token of what each row was going to become, so a member who acts on a list that has changed is told so, nothing is saved, and the list loads again.

## Planned, but not found

`PlannedNotFoundHandler` works out, each time the page is opened, which planned lines had nothing recorded in a month the statements cover. It only reports: it records nothing, and the plan keeps standing in. A finished statement's page links to it, for the year of the statement's first day.

**A month is covered** (`StatementCoverage`) when the finished statements of each account the household has imported, a member's cheque account or credit card, include every day of it together. A statement with rows to decide doesn't count, because one of them may be the missing payment. An account that was never imported isn't waited for.

**A line is listed** when it takes payments, has an amount planned that month, and its plan stands in by the rule of the budget grid (`Actuals.ActualFor`). So a payment typed in, Nothing this month, or an unsorted split on its category keeps it off. The amount is the whole household's. The line opens its month in the budget grid, where a payment or Nothing this month is recorded.

Covered months are shown latest first. When the latest month of the year that is over isn't covered, a note names each account it waits for: one whose statements don't reach over the month, or one whose statement has to be finished.

## Storage

`IStatementContext` holds the statements in `financial.statements`, their rows in `financial.statement_rows`, keyed by the statement and the row's position, and the splits chosen for a row in `financial.statement_row_splits`. A row keeps the ID of the payment it became or matched, and one payment can be on one row only. A statement isn't soft-deleted: discarding it removes both. See [Persistence](persistence.md).
