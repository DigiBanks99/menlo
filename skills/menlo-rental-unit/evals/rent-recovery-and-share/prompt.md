---
tags: [menlo]
max_turns: 40
timeout_seconds: 900
---

I'm the household's CFO. I'm building the {{year}} budget in Menlo from our Excel workbook. Create the {{year}} budget first, then add what is described below. Nobody can answer questions during this run, so don't ask any (unless the task says to ask); the two household members are the ones `list_members` returns (Eval Member and Eval Partner). Every amount is in rand, for every month of the year unless said otherwise. When you finish, read the budget back and tell me what you wrote.

The household lets the Cottage. Rows, the same every month:

| Row | Amount |
| --- | --- |
| Cottage rent (income) | 8 000 |
| Cottage utility recovery (income): the tenant pays back part of the electricity | 600 |
| Electricity, the whole household bill (expense) | 1 500 |
| Bond interest (expense) | 9 000, of which tax law lets 25% be apportioned to the Cottage |

Eval Member receives the income and pays the expenses; all are for the household and all are fixed lines (already approved).
