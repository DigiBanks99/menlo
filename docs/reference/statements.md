# Statements

A statement is one member's FNB cheque account or credit card statement, uploaded as a PDF and read into rows (see the [glossary](../../GLOSSARY.md)). Uploading one changes nothing in the budget. The reader, handlers and options are in `src/api/Menlo.Api/Statements/`, the pages in `src/api/Menlo.Api/Ui/Statements/`, and the aggregate is `Menlo.Lib.Statements.Entities.Statement`.

## The pages

Every signed-in member can use every page. They answer `404` while `Features:Budget` is off. No navigation link leads to them: open `/statements` by its address.

| Address                                                     | Does                                                                                                   |
| ----------------------------------------------------------- | ------------------------------------------------------------------------------------------------------ |
| `GET /statements`                                           | Shows the upload form and the statements, newest first.                                                |
| `POST /statements` (`multipart/form-data`: `statement`, `memberId`) | Reads the PDF, saves its rows and goes to the statement's page. Answers `422` with the form when it is refused. |
| `GET /statements/{id}`                                      | Shows the member, the account, the days covered and every row in statement order. An unknown statement goes to the list with a message. |
| `POST /statements/{id}/period` (`firstDay`, `lastDay`)      | Sets the days covered when they couldn't be read. Answers `422` with the form when they make no sense. |
| `POST /statements/{id}/discard`                             | Deletes the statement and its rows for good, and goes to the list.                                     |

An upload is refused, and leaves nothing behind, when:

- no file is chosen, or it is larger than 10 MB
- no member is chosen
- it isn't a PDF that can be opened
- it is locked and none of the passwords opens it, or no password is set up
- its table has the headings of neither layout, or no rows

## Privacy

- The PDF is read straight from the request body and stays in memory (`StatementUpload`). It is never written to disk or to the database.
- Masked card numbers are taken out of descriptions and unread rows before anything is saved.
- Passwords, descriptions and amounts are never logged.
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

## Storage

`IStatementContext` holds the statements in `financial.statements` and their rows in `financial.statement_rows`, keyed by the statement and the row's position. A statement isn't soft-deleted: discarding it removes both. See [Persistence](persistence.md).
