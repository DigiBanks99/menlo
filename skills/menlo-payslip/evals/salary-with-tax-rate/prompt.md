---
tags: [menlo]
max_turns: 40
timeout_seconds: 900
---

I'm the household's CFO. I'm building the {{year}} budget in Menlo from our Excel workbook. Create the {{year}} budget first, then add what is described below. Nobody can answer questions during this run, so don't ask any (unless the task says to ask); the two household members are the ones `list_members` returns (Eval Member and Eval Partner). Every amount is in rand, for every month of the year unless said otherwise. When you finish, read the budget back and tell me what you wrote.

Eval Member's payslip sheet ('Main job'), the same every month:

| Row | Amount |
| --- | --- |
| Basic salary | 50 000 |
| Employer pension contribution | 2 500 |
| Employee pension (taken before tax) | 3 000 |
| PAYE (estimated, 21.5% of gross pay) | 10 750 |
| Medical aid (employee, after tax) | 1 800 |
| Net pay | 34 450 |
