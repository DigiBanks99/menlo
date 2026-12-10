---
tags: [menlo]
max_turns: 40
timeout_seconds: 900
---

I'm the household's CFO. I'm building the {{year}} budget in Menlo from our Excel workbook. Create the {{year}} budget first, then add what is described below. Nobody can answer questions during this run, so don't ask any (unless the task says to ask); the two household members are the ones `list_members` returns (Eval Member and Eval Partner). Every amount is in rand, for every month of the year unless said otherwise. When you finish, read the budget back and tell me what you wrote.

The workbook has a Housing block:

| Row | Every month |
| --- | --- |
| Rent | 12 000 |
| Rates and taxes | 1 500 |
| Total housing | 13 500 |
| Total expenses | 13 500 |

Eval Member pays everything and it is for the household. Types, already approved by me: Rent is fixed and Rates and taxes is fixed.
