---
tags: [menlo]
max_turns: 40
timeout_seconds: 900
---

I'm the household's CFO. I'm building the {{year}} budget in Menlo from our Excel workbook. Create the {{year}} budget first, then add what is described below. Nobody can answer questions during this run, so don't ask any (unless the task says to ask); the two household members are the ones `list_members` returns (Eval Member and Eval Partner). Every amount is in rand, for every month of the year unless said otherwise. When you finish, read the budget back and tell me what you wrote.

We expect the Cottage to be let from September. A rental unit named Cottage must exist. In the workbook, these lines change once it is let (all fixed lines already approved, all for the household):

| Line | Until August | From September |
| --- | --- | --- |
| Electricity | 1 500, paid by Eval Member | 1 800 |
| Rates and taxes | 2 000, paid by Eval Member | the Cottage carries 30% of it |
| Internet | 900, paid by Eval Member | 900, paid half by Eval Member and half by Eval Partner |

Eval Member pays all three lines until the cottage is let.
