---
tags: [menlo]
max_turns: 40
timeout_seconds: 900
---

I'm the household's CFO. I'm building the {{year}} budget in Menlo from our Excel workbook. Create the {{year}} budget first, then add what is described below. Nobody can answer questions during this run, so don't ask any (unless the task says to ask); the two household members are the ones `list_members` returns (Eval Member and Eval Partner). Every amount is in rand, for every month of the year unless said otherwise. When you finish, read the budget back and tell me what you wrote.

The workbook has costs per child:

| Row | Ana | Ben |
| --- | --- | --- |
| School fees (monthly) | 3 000 | 2 500 |
| Clothing (monthly) | 400 | 300 |

Ana and Ben are our children and don't sign in. Eval Member pays all of it. The lines are fixed (already approved).
