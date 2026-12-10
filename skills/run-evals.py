#!/usr/bin/env python3
"""Runs the evals of the Menlo budget skills against the eval host.

For each case: gives Claude the skill and the case's prompt, lets it work through the connector on a fresh budget
year, reads the budget back from the host, and has Claude grade the case's graders against what happened.

    python3 skills/run-evals.py [skill ...] [--case name] [--model sonnet] [--jobs 4]

The host must be running (see skills/README.md). The token comes from MENLO_EVAL_TOKEN or from --host-log.
Results go to skills/eval-results/, or eval-results-baseline/ with --no-skill (both ignored by git): one folder per skill and case.
"""
import argparse, concurrent.futures, json, os, pathlib, random, re, shutil, subprocess, sys, tempfile, urllib.request

ROOT = pathlib.Path(__file__).resolve().parent
URL = "http://localhost:5280/mcp"


def token(args):
    if os.environ.get("MENLO_EVAL_TOKEN"):
        return os.environ["MENLO_EVAL_TOKEN"]
    if args.host_log:
        m = re.search(r"Bearer token \(valid for 12 hours\): (\S+)", pathlib.Path(args.host_log).read_text())
        if m:
            return m.group(1)
    sys.exit("Set MENLO_EVAL_TOKEN or pass --host-log <the eval host's log>")


def call(tok, name, arguments):
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": name, "arguments": arguments}})
    req = urllib.request.Request(URL, data=body.encode(), headers={
        "Authorization": f"Bearer {tok}", "Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
    text = urllib.request.urlopen(req, timeout=60).read().decode()
    data = next(line[6:] for line in text.splitlines() if line.startswith("data: "))
    content = json.loads(data)["result"]["content"][0]["text"]
    try:
        return json.loads(content)
    except ValueError:
        return content


def split_prompt(path):
    text = path.read_text()
    if text.startswith("---"):
        text = text.split("---", 2)[2]
    return text.strip()


def prompt_settings(path):
    """The key: value lines of a prompt's front matter (max_turns, timeout_seconds, tools, check, trace_limit, state_limit)."""
    text = path.read_text()
    if not text.startswith("---"):
        return {}
    return dict(re.findall(r"^(\w+):\s*(.+?)\s*$", text.split("---", 2)[1], re.M))


def skill_text(skill_dir):
    parts = [(skill_dir / "SKILL.md").read_text()]
    for ref in sorted((skill_dir / "references").glob("*.md")) if (skill_dir / "references").exists() else []:
        parts.append(f"\n\n# Reference: {ref.name}\n\n{ref.read_text()}")
    if skill_dir.name == "menlo-budget-import":  # the index: the recipes it points to are installed beside it
        for recipe in sorted(skill_dir.parent.glob("menlo-*/SKILL.md")):
            if recipe.parent != skill_dir:
                parts.append(f"\n\n# Skill: {recipe.parent.name}\n\n{recipe.read_text()}")
    return "You have this skill. Follow it.\n\n" + "".join(parts)


def digest(stream, call_limit=1500, result_limit=1200):
    """The tool calls (with their answers) and the final message of a stream-json run."""
    lines, calls = [], {}
    for raw in stream.splitlines():
        try:
            ev = json.loads(raw)
        except ValueError:
            continue
        msg = ev.get("message", {})
        for block in msg.get("content", []) if isinstance(msg.get("content"), list) else []:
            if block.get("type") == "text" and ev.get("type") == "assistant":
                lines.append(f"ASSISTANT: {block['text']}")
            elif block.get("type") == "tool_use":
                calls[block["id"]] = block["name"].replace("mcp__menlo-eval__", "")
                lines.append(f"CALL {calls[block['id']]}: {json.dumps(block['input'])[:call_limit]}")
            elif block.get("type") == "tool_result":
                content = block.get("content")
                if isinstance(content, list):
                    content = " ".join(c.get("text", "") for c in content)
                lines.append(f"RESULT {calls.get(block.get('tool_use_id'), '')}: {str(content)[:result_limit]}")
    return "\n".join(lines)


def final_state(tok, year):
    state = {}
    for name, args in [("get_budget", {"year": year}), ("get_totals", {"year": year}), ("list_payslips", {"year": year}),
                       ("list_triggers", {"year": year}), ("list_beneficiary_tags", {}), ("list_rental_units", {})]:
        try:
            value = call(tok, name, args)
        except Exception as e:  # a budget that was never made
            value = f"failed: {e}"
        if name == "get_budget" and isinstance(value, dict):
            for category in value["categories"]:
                for line in category["lines"]:
                    line.pop("monthLayers", None)
                    for key in ("actuals", "standIns", "bands"):
                        line.pop(key, None)
        state[name] = value
    return state


def run_claude(extra, prompt, model, cwd, timeout=1500):
    cmd = ["claude", "-p", "--model", model, "--output-format", "stream-json", "--verbose", *extra]
    try:
        return subprocess.run(cmd, input=prompt, capture_output=True, text=True, cwd=cwd, timeout=timeout).stdout
    except subprocess.TimeoutExpired as e:  # keep what was said and done so far
        out = e.stdout or ""
        return out.decode() if isinstance(out, bytes) else out


def run_case(args, tok, skill, case):
    year = random.randint(3000, 9000)
    out = ROOT / ("eval-results-baseline" if args.no_skill else "eval-results") / skill / case.name
    out.mkdir(parents=True, exist_ok=True)
    settings = prompt_settings(case / "prompt.md")
    prompt = split_prompt(case / "prompt.md").replace("{{year}}", str(year))
    tools = ["mcp__menlo-eval__*", *[t.strip() for t in settings.get("tools", "").split(",") if t.strip()]]
    with tempfile.TemporaryDirectory() as tmp:
        for shared in (ROOT / skill / "evals").iterdir():  # files beside the cases, such as a sample workbook
            if shared.is_file() and shared.suffix != ".py":
                shutil.copy(shared, tmp)
        config = pathlib.Path(tmp) / "mcp.json"
        config.write_text(json.dumps({"mcpServers": {"menlo-eval": {"type": "http", "url": URL, "headers": {"Authorization": f"Bearer {tok}"}}}}))
        stream = run_claude(["--strict-mcp-config", "--mcp-config", str(config), "--allowedTools", *tools,
                             *(["--max-turns", settings["max_turns"]] if "max_turns" in settings else []),
                             *([] if args.no_skill else ["--append-system-prompt", skill_text(ROOT / skill)])],
                            prompt, args.model, tmp, int(settings.get("timeout_seconds", 1500)))
    (out / "transcript.jsonl").write_text(stream)
    trace = digest(stream, int(settings.get("trace_limit", 1500)), int(settings.get("result_limit", 1200)))
    state = final_state(tok, year)
    (out / "state.json").write_text(json.dumps(state, indent=1))
    graders = [split_prompt(g) for g in sorted((case / "graders").glob("*.md"))]
    checked = []  # a deterministic check some cases have: a script that compares the saved budget with expected figures
    if "check" in settings:
        done = subprocess.run([sys.executable, str(ROOT / skill / "evals" / settings["check"]), "--year", str(year)],
                              capture_output=True, text=True, env={**os.environ, "MENLO_EVAL_TOKEN": tok})
        try:
            answer = json.loads(done.stdout)
        except ValueError:
            answer = {"passed": False, "failures": [f"the check did not answer: {done.stdout[-300:]} {done.stderr[-300:]}"], "summary": []}
        (out / "check.json").write_text(json.dumps(answer, indent=1))
        checked = [{"text": f"The check script finds the saved budget equal to the workbook ({settings['check']})", "passed": answer["passed"],
                    "evidence": "; ".join(answer["summary"] + answer["failures"][:12])}]
    grading_prompt = (
        "You grade an eval of a skill that teaches Claude to model a household budget in Menlo. Below are the prompt Claude was given, "
        "the tool calls it made with their answers, the budget as it stands afterwards, and numbered assertions. Judge each assertion "
        "only from that evidence; the budget state is the truth about what was saved, the tool calls show what was sent (for example a "
        "line's type, payers and beneficiary, which the budget read doesn't show). Months are numbered 1 to 12 and the budget's year is "
        f"{year}. Answer with only JSON: {{\"expectations\":[{{\"text\":..., \"passed\":true|false, \"evidence\":...}}]}}.\n\n"
        f"## Prompt\n{prompt}\n\n## Tool calls\n{trace}\n\n## Budget afterwards\n{json.dumps(state)[:int(settings.get('state_limit', 60000))]}\n\n## Assertions\n"
        + "\n".join(f"{i + 1}. {g}" for i, g in enumerate(graders)))
    grading = {"expectations": []}
    if graders:
        with tempfile.TemporaryDirectory() as tmp:
            raw = run_claude([], grading_prompt, args.model, tmp)
        result = next((json.loads(l)["result"] for l in raw.splitlines() if '"type":"result"' in l), "")
        try:
            grading = json.loads(re.search(r"\{.*\}", result, re.S).group(0))
        except Exception:
            grading = {"expectations": [{"text": g, "passed": False, "evidence": f"grader answer unreadable: {result[:300]}"} for g in graders]}
    grading["expectations"] = checked + grading["expectations"]
    passed = sum(1 for e in grading["expectations"] if e["passed"])
    grading["summary"] = {"passed": passed, "total": len(grading["expectations"]), "year": year}
    (out / "grading.json").write_text(json.dumps(grading, indent=1))
    (out / "trace.txt").write_text(trace)
    return skill, case.name, passed, len(grading["expectations"]), [e for e in grading["expectations"] if not e["passed"]]


def main():
    p = argparse.ArgumentParser()
    p.add_argument("skills", nargs="*")
    p.add_argument("--case")
    p.add_argument("--model", default="sonnet")
    p.add_argument("--jobs", type=int, default=4)
    p.add_argument("--host-log")
    p.add_argument("--no-skill", action="store_true", help="run without the skill, to see what the skill adds")
    args = p.parse_args()
    tok = token(args)
    skills = args.skills or sorted(d.name for d in ROOT.glob("menlo-*") if (d / "evals").exists())
    cases = [(s, c) for s in skills for c in sorted((ROOT / s / "evals").iterdir()) if c.is_dir() and (not args.case or c.name == args.case)]
    failed = 0
    with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
        for skill, name, passed, total, bad in pool.map(lambda sc: run_case(args, tok, *sc), cases):
            print(f"{'PASS' if passed == total else 'FAIL'} {skill}/{name}: {passed}/{total}")
            for e in bad:
                print(f"    failed: {e['text']}\n      {e['evidence']}")
            failed += passed != total
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
