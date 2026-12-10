---
name: menlo-beneficiary
description: Models costs per child (school fees, clothes, activities, parties) in Menlo with one line per child, each tagged with that child as its beneficiary, through the Menlo connector. Use it whenever a workbook row or block of rows is for a child or another person who doesn't sign in to Menlo, or when someone asks to track what each child costs, even if they never say "beneficiary".
---

# Beneficiary: one line per child

A line has exactly one **beneficiary**: a member (`{ memberId }`), a beneficiary tag (`{ tagId }`) or the household (`{ household: true }`). A tag stands in for a person who doesn't sign in, such as a child. The payer is who pays; the beneficiary is who the money is for.

## How writes work

Every tool that changes a budget takes `year`, `version` and a list of `items`. Take `version` from `get_budget` or the last answer. Accepted items are saved; a refused item comes back with a `code` and `reason`. A stale `version` refuses the whole call (`Budget.Changed`). Tags belong to the household, not to a year.

## What a workbook row becomes

- A cost for one child: one line, tagged with that child.
- A cost for several children (school fees for three children on one row, or a "Children" block): **one line per child**, each with that child's amount and tag. A line can't be shared between beneficiaries. When the workbook has only a combined amount, ask how it divides.
- The category is the topic ("School fees", "Clothing", "Activities", "Parties"), not the child. Name each line after the child so names stay unique in the category: "School fees - Ana".
- A cost for the household as a whole, or for an adult, is not a tag: use `{ household: true }` or that member.
- The payer stays whoever pays (see menlo-who-pays).

## Steps

1. `list_beneficiary_tags` to see which children exist. Names are compared ignoring case.
2. `add_beneficiary_tags` with `{ name }` for each child that is missing (the answer's `id` is the tag id). Use the name the workbook uses.
3. `add_categories` for the topics, then `add_lines` with `beneficiary: { tagId }`, one item per child per topic (see menlo-categories-and-lines for the rest of a line's fields).
4. `commit_amounts` for each line's amounts.

## Check

`get_budget` for the category: there must be one line per child per topic, each with its own months matching the workbook, and the category total must equal the workbook's total for that topic. A tag typo creates a second child: `list_beneficiary_tags` should show each child once (`rename_beneficiary_tags` fixes a name).
