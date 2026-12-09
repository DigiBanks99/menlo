---
name: triage-issue
description: Triage Menlo's GitHub issues. Sort new or unsorted issues into a kind (bug, tech debt, requirement, spec), check them against the Definition of Ready, set their Status, Priority, Area and Phase on the Menlo Roadmap project, and say what each needs next. Use whenever the user asks to triage, groom, sort, review the backlog or inbox, or asks whether an issue is ready, even if they never say "triage".
---

# Triage

Triage decides, for each issue, what it is and what happens next. It does not fix, shape or build anything. The model, labels and checklists are in `docs/reference/work-items.md`; read it first and follow it, not this file, where they differ.

## Rules

- The owner decides. Recommend, and wait for the answer. If an issue can be read more than one way, ask before changing it.
- Ask one question at a time, most important first. Hold the rest.
- Use only the choice the owner made. Don't swap in a different option you prefer.
- Never edit a closed issue. Never close one (a PR's `Closes` does that). Never add or change an owner-approval line.
- Refer to issues by title, plus what they cover, never a bare number.
- Real household details stay out of issues and comments: the repo is open source.
- Triage never moves an issue to **In progress** or **Done**.
- Prefer no change over a guessed one: no guessed kind, duplicate, area or root cause. Say what is unknown.
- Triage is idempotent. If an issue already has a triage comment and the labels and project fields it recommended, leave it alone unless something has changed since.

## Process

1. **Pick the set.** Without a target, list the unsorted issues: open, on no kind label or not on the project, or in **Backlog**.

   ```shell
   gh issue list --state open -L 200 --json number,title,labels,projectItems,updatedAt
   ```

   With a target (an issue, a label, "the backlog"), use that. Show the user the set as a short list before starting.

2. **Read each issue** in full, with its comments, parent and sub-issues. Note the reporter's words, expected and observed behaviour, how often and when it happens, any error text, and links to related issues, commits or PRs. Use what is already in the thread before asking the reporter for more.

3. **Trace the cause, briefly.** For a bug or tech debt, do a bounded pass in the code and `docs/`: find the path from the reported action to the observed result, and check recent history if it looks like a regression (`git log`, `gh pr list --state all --search`). Check whether a merged commit or open PR already addresses it. Keep confirmed facts apart from hypotheses, and label hypotheses as such. A report the code contradicts is a finding, not an assumption. This pass doesn't need a full root cause; it needs to be enough to classify and size the issue correctly. If the code can't be read, say so and classify conservatively.

4. **Look for duplicates.** Search open and closed issues by error text, area, trigger and symptom (`gh issue list --state all --search "<terms>"`). Pick one outcome:
   - **Confident duplicate:** same signature, or same area, trigger and symptom, or a confirmed shared cause. Recommend a comment linking the original; the owner closes it.
   - **Possibly related:** a shared cause is plausible but unproven. Link it as uncertain and change nothing.
   - **Weak resemblance** or **no match:** carry on.

   A long-closed issue is a regression lead, not automatically a duplicate.

5. **Decide the kind**, one per issue:

   | It is | When | Label |
   | --- | --- | --- |
   | Bug | Menlo or a doc contradicts intended behaviour; fixing restores the intent | `bug` |
   | Tech debt | Deferred or missed work serving developers and testers: tests, docs, dev conveniences, accepted risks | `tech-debt` |
   | Requirement | New or changed behaviour for the household: the what and why | `requirement` |
   | Spec or Task | A slice of a Requirement. It needs a parent Requirement | `spec`, `task` |

   If fixing it would change intended behaviour, it is not a bug or tech debt. It is a Spec under its Requirement, or a new Requirement. If it is a question, a duplicate or already fixed, say so and suggest closing it with a comment; the owner closes it.

6. **Check readiness** for its kind, against the checklist in `work-items.md`.
   - Bug or tech debt: "Ready: bugs and tech debt".
   - Spec: "Definition of Ready".
   - Requirement: it is never Ready itself. Is it a stub (Backlog), or does it need `/to-requirement`, `/wayfinder` or `/to-specs`?

   Bug reports often lack a reproduction. Reproduce it when that is cheap (a test, `aspire` with `playwright-cli`, reading the code); otherwise list exactly what is missing. Ask for one missing fact at a time.

7. **Recommend an outcome**, one per issue:

   | Outcome | Status | Meaning |
   | --- | --- | --- |
   | Ready | Ready + `ready-for-agent` | Meets every checklist item. Bugs and tech debt only; a Spec goes Ready after its own Definition of Ready check |
   | Needs a decision | Refining | A decision is open or something is ambiguous. Comment what needs deciding |
   | Needs shaping | Backlog or Refining | A Requirement to take through `/to-requirement`, `/wayfinder` or `/to-specs` |
   | Parked | Backlog | Valid, not now |
   | Not doing | unchanged | Confident duplicate, already fixed, or out of scope. Comment why; the owner closes it |

   Any ambiguity means it is not Ready. Move it to Refining and say why.

8. **Confirm with the owner**, one issue at a time unless they've said to take the batch. State your recommendation and the one reason that matters most. Apply nothing before they answer.

9. **Apply** what was confirmed:
   - Add the kind label and make sure the issue is on the project (`gh issue edit`, then `gh project item-add` as in "Agents and issues" in `work-items.md`).
   - Set Status, Priority, Area and Phase. Look up field and option IDs with `gh project field-list 2 --owner DigiBanks99 --format json`; set Area by name.
   - Add `ready-for-agent` only together with Status Ready, and only when every checklist item is met.
   - Comment once per issue, leading with the outcome: the kind, the outcome, links to any duplicate or related issue, and what is still needed. For a bug you reproduced, include the steps and result.
   - For a bug or tech debt issue missing a checklist item you can fill in from the code (affected areas, origin), you may edit the body, and the comment says what changed and why.

10. **Summarise** at the end: a table of issue (by title), kind, outcome and next step, with anything you left alone and why.

## Priority

- **High:** the household is blocked or loses data or money; a security hole; it blocks other Ready work.
- **Medium:** a real defect or step on the way to a Requirement, with a workaround or no deadline.
- **Low:** polish, convenience, cleanup.

Priority is a recommendation like the rest: the owner can override it.
