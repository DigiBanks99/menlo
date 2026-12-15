#!/usr/bin/env python3
"""The import eval's check: compares the budget an import left in Menlo with the sample workbook, month by month.

The expected figures come from the workbook's cached values (openpyxl, data_only), not from a model, and the
comparison is plain arithmetic. Run by skills/run-evals.py after the import case, or by hand:

    python3 skills/menlo-budget-import/evals/check_import.py --year 4321 [--expected]   # token: MENLO_EVAL_TOKEN

Prints a JSON answer: {"passed": bool, "failures": [...], "summary": [...]}. With --expected it prints the
expected figures instead and needs no host.

What is checked (Requirement #1000: "every line's planned amount, and each member's, the household's and each
rental unit's totals, equal the workbook month by month, to the cent; tax within 0.05%"):

1. Lines. Every row of the workbook that holds its own amounts, at the grain the CFO answers give in the eval's
   prompt (one line per child per sheet; the rows Person1 and Person2 both carry for the house help, garden,
   water and rates are one line; the flat's tax is a line), has a line in Menlo with the same twelve months, to the
   cent, and Menlo has no other line with an amount. Names don't matter, only the months.
2. Payslips. Net pay and tax of each payslip. A payslip's tax is a percentage of its gross, so it is compared within 0.05%.
3. Members and household. Income, expenses and net of each member and of the household. A total that includes
   a payslip's tax may differ from the workbook by the tax's allowed 0.05%; every other figure is exact.
4. The rental unit. Its income is the rent plus the electricity recovery; its expenses are the unit's 12% of the
   shared costs from the month it is let. The workbook doesn't total the unit, so these figures are derived from
   Flat!B13 (12%), Huis row 10 (the months it is let) and the lines the CFO names as shared.
"""
import argparse, json, os, pathlib, re, sys, urllib.request
from decimal import Decimal, ROUND_HALF_UP

HERE = pathlib.Path(__file__).resolve().parent
WORKBOOK = HERE / "BudgetExample.xlsx"
URL = "http://localhost:5280/mcp"
MONTHS = range(12)
SHARED_PERCENT = 12  # Flat!B13 = 60/500
SHARED_LINES = ["Huis hulp", "Tuin dienste", "Water", "Erfbelasting", "Menclose", "Elektrisiteit"]


def cents(x):
    return Decimal(str(x)).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)


def expected():
    import openpyxl
    wb = openpyxl.load_workbook(WORKBOOK, data_only=True)

    def row(sheet, r, first=2):
        """Twelve months of a row, January first. first is the column of January (2 = B)."""
        ws = wb[sheet]
        out = []
        for c in range(first, first + 12):
            v = ws.cell(r, c).value
            out.append(0.0 if v in (None, "") else float(v))
        return out

    def add(*rows):
        return [round(sum(x), 2) for x in zip(*rows)]

    def sub(a, b):
        return [round(x - y, 2) for x, y in zip(a, b)]

    p1 = lambda r: row("Person1", r)
    p2 = lambda r: row("Person2", r)
    lines = []  # name, payer (1 or 2), months, kind ('plain', 'payslip', or 'flat tax')

    def line(name, payer, months, kind="plain", shared=False):
        lines.append({"name": name, "payer": payer, "months": [round(m, 2) for m in months], "kind": kind, "shared": shared})

    # Payslips. Person1: salary and bonus are earnings, the company expenses are deducted from pay.
    for r in (4, 10):
        line(f"Person1 {wb['Person1'].cell(r, 1).value}", 1, p1(r), "payslip")
    for r in range(14, 23):
        line(f"Person1 {wb['Person1'].cell(r, 1).value}", 1, p1(r), "payslip")
    line("Person2 Salary", 2, p2(5), "payslip")

    # Income that isn't on a payslip.
    for r in (5, 6, 7, 8, 9):
        line(f"Person1 {wb['Person1'].cell(r, 1).value}", 1, p1(r))
    line("Person2 Flat", 2, p2(6))
    line("Person2 Tax Return", 2, p2(7))

    # Expenses on Person1's sheet, one line each unless the row rolls up the children.
    rolled_up = {32: "Skool", 46: "Klere", 47: "Geskenke", 48: "Partytjies", 50: "Buitemuurs"}
    merged = {31: p2(23), 41: p2(24), 57: p2(22), 58: p2(25)}  # the other member's row for the same cost from the month the flat is let
    shared_rows = {30: "Elektrisiteit", 31: "Water", 41: "Erfbelasting", 42: "Menclose", 57: "Huis hulp", 58: "Tuin dienste"}
    for r in range(24, 60):
        name = wb["Person1"].cell(r, 1).value
        if r in rolled_up:
            continue
        months = p1(r)
        payer = 1
        if r in merged:
            months = add(months, merged[r])
        line(f"Person1 {name}", payer, months, shared=r in shared_rows)
        if r in shared_rows:
            lines[-1]["share_name"] = shared_rows[r]
    # The children's sheets: the child's own row.
    for child_row in (5, 9, 13):
        line(f"Skool {wb['Skool'].cell(child_row, 1).value}", 1, row("Skool", child_row))
    for r in (4, 10, 16, 22, 27):
        line(f"Klere {wb['Klere'].cell(r, 1).value}", 1, row("Klere", r))
    # Person1's Klere row also carries a typed +2000 in June that is not on the Klere sheet.
    klere_extra = sub(p1(46), row("Klere", 3))
    line("Klere extra", 1, klere_extra)
    for r in (4, 7, 10, 13, 16, 19):
        line(f"Geskenke {wb['Geskenke'].cell(r, 1).value}", 1, row("Geskenke", r))
    for r in (4, 10, 16):
        line(f"Partytjies {wb['Partytjies'].cell(r, 1).value}", 1, row("Partytjies", r))
    for r in (4, 7, 10):
        line(f"Buitemuurs {wb['Buitemuurs'].cell(r, 1).value}", 1, row("Buitemuurs", r, first=4))

    # Expenses on Person2's sheet that aren't also on Person1's.
    for r in (16, 18, 19, 20, 26):
        line(f"Person2 {wb['Person2'].cell(r, 1).value.strip()}", 2, p2(r))
    # The tax on the flat's rent is in Person2's tax row; the rest of that row is 25% of salary.
    huis_tax = row("Huis", 14)
    salary2 = p2(5)
    assert add([0.25 * s for s in salary2], huis_tax) == [round(x, 2) for x in p2(9)], "Person2's tax is 25% of salary plus Huis row 14"
    line("Tax on the flat's rent", 2, huis_tax)

    # Who pays what changes in September for the four shared costs: Person1 until August, Person2 from September.
    let = [m >= 8 for m in MONTHS]  # months 9..12
    assert [v > 0 for v in row("Huis", 10)] == let, "the flat is let from September"
    for l in lines:
        if l["name"].split(" ", 1)[1] in ("Water and Sanitation", "Rates and Levies", "Huis Hulp", "Tuin Dienste"):
            l["payer_split"] = "p1_until_august_then_p2"

    # Self-consistency: the lines add up to the workbook's own totals.
    expense_p1 = [0.0] * 12
    expense_p2 = [0.0] * 12
    for l in lines:
        if l["kind"] == "payslip":
            continue
        name = l["name"]
        if name in ("Person1 Tax Return", "Person1 Ebucks", "Person1 Recruitment Bonus", "Person1 Elektrisiteit Rebate",
                    "Person1 Ontrekking", "Person2 Flat", "Person2 Tax Return"):
            continue
        for m in MONTHS:
            if l.get("payer_split"):
                to_p2 = m >= 8
                if to_p2:
                    expense_p2[m] += l["months"][m]
                else:
                    expense_p1[m] += l["months"][m]
            elif l["payer"] == 1:
                expense_p1[m] += l["months"][m]
            else:
                expense_p2[m] += l["months"][m]
    expense_p1 = [round(x, 2) for x in expense_p1]
    expense_p2 = [round(x, 2) for x in expense_p2]
    assert expense_p1 == [round(x, 2) for x in p1(23)], ("Person1's expense lines don't add to Normal Expenses", expense_p1, p1(23))
    assert expense_p2 == add(p2(12), huis_tax), "Person2's expense lines add to Normal Expenses plus the flat tax"

    # Payslips.
    tax1 = p1(12)
    tax2 = [round(0.25 * s, 2) for s in salary2]
    net1 = sub(sub(add(p1(4), p1(10)), tax1), p1(13))
    net2 = sub(salary2, tax2)
    other_income1 = add(p1(5), p1(6), p1(7), p1(8), p1(9))
    other_income2 = add(p2(6), p2(7))
    income1 = add(net1, other_income1)
    income2 = add(net2, other_income2)
    assert sub(income1, expense_p1) == [round(x, 2) for x in p1(60)], "Person1's net is the Savings row"
    assert sub(income2, expense_p2) == [round(x, 2) for x in p2(27)], "Person2's net is the Savings row"
    family = row("Family Budget", 5, first=3)
    assert add(sub(income1, expense_p1), sub(income2, expense_p2)) == [round(x, 2) for x in family], "the household's net is the Family Budget's Savings row"

    members = {
        1: {"income": income1, "expenses": expense_p1, "net": sub(income1, expense_p1), "tax": tax1},
        2: {"income": income2, "expenses": expense_p2, "net": sub(income2, expense_p2), "tax": tax2},
    }
    household = {k: add(members[1][k], members[2][k]) for k in ("income", "expenses", "net")}
    household["tax"] = add(tax1, tax2)

    # The rental unit: the rent and the electricity recovery, and 12% of the shared costs from the month it is let.
    rent = row("Huis", 10)
    recovery = p1(8)
    shared_costs = [l for l in lines if l.get("shared")]
    unit_expenses = [0.0] * 12
    for l in shared_costs:
        for m in MONTHS:
            if let[m]:
                unit_expenses[m] += float(cents(Decimal(str(l["months"][m])) * SHARED_PERCENT / 100))
    unit = {"income": add(rent, recovery), "expenses": [round(x, 2) for x in unit_expenses]}
    unit["profit"] = sub(unit["income"], unit["expenses"])
    return {"lines": lines, "members": members, "household": household, "unit": unit,
            "payslips": {1: {"net": net1, "tax": tax1}, 2: {"net": net2, "tax": tax2}}}


# ---- reading Menlo

def token():
    if os.environ.get("MENLO_EVAL_TOKEN"):
        return os.environ["MENLO_EVAL_TOKEN"]
    sys.exit("Set MENLO_EVAL_TOKEN")


def call(tok, name, arguments):
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": name, "arguments": arguments}})
    req = urllib.request.Request(URL, data=body.encode(), headers={
        "Authorization": f"Bearer {tok}", "Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
    text = urllib.request.urlopen(req, timeout=120).read().decode()
    data = next(line[6:] for line in text.splitlines() if line.startswith("data: "))
    content = json.loads(data)["result"]["content"][0]["text"]
    try:
        return json.loads(content)
    except ValueError:
        return content


def close(a, b, tolerance=0.0):
    return abs(a - b) <= 0.005 + tolerance


def check(year, tok):
    exp = expected()
    failures, summary = [], []
    budget = call(tok, "get_budget", {"year": year})
    if not isinstance(budget, dict):
        return {"passed": False, "failures": [f"no budget for {year}: {budget}"], "summary": []}
    payslips = call(tok, "list_payslips", {"year": year})
    net_pay_ids = {p["netPay"]["lineId"] for p in payslips if isinstance(p.get("netPay"), dict) and "lineId" in p["netPay"]}
    # A payslip's tax line follows its payslip's gross, so it is checked with the payslips, not as a workbook row
    tax_line_ids = {l["lineId"] for p in payslips for l in p.get("lines", []) if str(l.get("kind")).lower() == "tax" and l.get("percentage")}
    members = call(tok, "list_members", {})
    by_name = {m["displayName"]: m["userId"] for m in members}
    ids = {1: by_name["Eval Member"], 2: by_name["Eval Partner"]}

    # 1. lines
    menlo = []
    for category in budget["categories"]:
        for l in category["lines"]:
            if l["id"] in net_pay_ids or l["id"] in tax_line_ids:
                continue
            months = [round(float(m), 2) for m in l["months"]]
            if any(months):
                menlo.append({"name": f"{category['name']} / {l['name']}", "months": months})
    wanted = [l for l in exp["lines"] if any(l["months"])]
    unmatched_menlo = list(menlo)
    missing = []
    for w in wanted:
        hit = next((m for m in unmatched_menlo if all(close(a, b) for a, b in zip(m["months"], w["months"]))), None)
        if hit:
            unmatched_menlo.remove(hit)
        else:
            missing.append(w)
    for w in missing:
        failures.append(f"line '{w['name']}' has no line with months {w['months']}")
    for m in unmatched_menlo:
        failures.append(f"line '{m['name']}' ({m['months']}) matches no row of the workbook")
    summary.append(f"lines: {len(wanted) - len(missing)} of {len(wanted)} workbook rows matched, {len(unmatched_menlo)} extra lines with amounts")

    # 2. payslips
    for number, who in ((1, "Eval Member"), (2, "Eval Partner")):
        slip = next((p for p in payslips if p.get("ownerId") == ids[number]), None)
        if slip is None:
            failures.append(f"{who} has no payslip")
            continue
        tax_line = next((l for l in slip["lines"] if str(l.get("kind")).lower() == "tax"), None)
        exp_tax = exp["payslips"][number]["tax"]
        if tax_line is None:
            failures.append(f"{who}'s payslip has no tax line")
        else:
            got = None
            for category in budget["categories"]:
                for l in category["lines"]:
                    if l["id"] == tax_line["lineId"]:
                        got = [float(x) for x in l["months"]]
            percentage = tax_line.get("percentage")
            if percentage is None:
                failures.append(f"{who}'s tax line has no percentage")
            elif percentage.get("basePayslipId") != slip["id"]:
                failures.append(f"{who}'s tax line is not a percentage of its payslip's gross")
            if got is None:
                failures.append(f"{who}'s tax line is not in the budget")
            else:
                for m in MONTHS:
                    if abs(got[m] - exp_tax[m]) > 0.0005 * exp_tax[m] + 0.005:
                        failures.append(f"{who}'s tax in month {m + 1} is {got[m]}, the workbook's is {exp_tax[m]} (more than 0.05% apart)")
        net = [float(x["planned"] if isinstance(x, dict) else x) for x in (slip["netPay"].get("months") or [])]
        if len(net) == 12:
            for m in MONTHS:
                if abs(net[m] - exp["payslips"][number]["net"][m]) > 0.0005 * exp_tax[m] + 0.005:
                    failures.append(f"{who}'s net pay in month {m + 1} is {net[m]}, the workbook's take-home is {exp['payslips'][number]['net'][m]}")
        else:
            failures.append(f"{who}'s net pay months unreadable: {slip['netPay']}")
    summary.append("payslips: net pay and tax compared for both members")

    # 3 and 4. totals
    totals = call(tok, "get_totals", {"year": year})
    units = call(tok, "list_rental_units", {})

    def compare(label, got_rows, want, tax=None):
        for m in MONTHS:
            row = next((r for r in got_rows if r["month"] == m + 1), None)
            if row is None:
                failures.append(f"{label}: month {m + 1} missing")
                continue
            for key in ("income", "expenses", "net", "profit"):
                if key not in want or key not in row:
                    continue
                tolerance = 0.0005 * tax[m] if tax and key != "expenses" else 0.0
                if not close(float(row[key]), want[key][m], tolerance):
                    failures.append(f"{label} {key} in month {m + 1} is {row[key]}, the workbook's is {want[key][m]}")

    members_answer = totals.get("members") or []
    compare("household", totals["household"], exp["household"], exp["household"]["tax"])
    for number, who in ((1, "Eval Member"), (2, "Eval Partner")):
        got = next((x for x in members_answer if x.get("memberId") == ids[number] or x.get("userId") == ids[number]), None)
        if got is None:
            failures.append(f"{who}'s totals missing from get_totals")
            continue
        rows = got.get("months") or got.get("totals") or got
        compare(who, rows if isinstance(rows, list) else [], exp["members"][number], exp["members"][number]["tax"])
    unit_answer = next(iter(totals.get("rentalUnits") or []), None)
    if unit_answer is None:
        failures.append("no rental unit in get_totals")
    else:
        rows = unit_answer.get("months") or unit_answer.get("totals") or []
        compare("rental unit", rows, exp["unit"])
    summary.append("totals: household, both members and the rental unit compared month by month")
    return {"passed": not failures, "failures": failures[:60], "summary": summary}


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--year", type=int)
    p.add_argument("--expected", action="store_true")
    args = p.parse_args()
    if args.expected:
        print(json.dumps(expected(), indent=1))
        return
    result = check(args.year, token())
    print(json.dumps(result, indent=1))
    sys.exit(0 if result["passed"] else 1)


if __name__ == "__main__":
    main()
