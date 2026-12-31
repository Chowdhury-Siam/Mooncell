"""Compare actual GitHub Actions job/step durations for two successful same-SHA runs.

Usage: python scripts/compare_ci.py COLD_RUN_ID WARM_RUN_ID
Alternatively pass two JSON files from gh run view --json headSha,conclusion,jobs.
"""
import datetime as dt
import json
from pathlib import Path
import subprocess
import sys


def load(value):
    if Path(value).is_file():
        return json.loads(Path(value).read_text())
    return json.loads(subprocess.check_output([
        "gh", "run", "view", value, "--json", "headSha,conclusion,jobs"
    ], text=True))


def duration(item):
    start, end = item.get("startedAt"), item.get("completedAt")
    if not start or not end or item.get("conclusion") == "skipped":
        return None
    return (dt.datetime.fromisoformat(end.replace("Z", "+00:00")) -
            dt.datetime.fromisoformat(start.replace("Z", "+00:00"))).total_seconds()


def compare(cold, warm, running_warm=False):
    if cold["headSha"] != warm["headSha"]:
        raise ValueError("Compare the same commit, not different source versions")
    if cold["conclusion"] != "success" or (warm["conclusion"] != "success" and not (running_warm and not warm["conclusion"])):
        raise ValueError("Both runs must have succeeded")
    cj, wj = ({j["name"]: j for j in run["jobs"]} for run in (cold, warm))
    for name in ("core", "android", "windows", "linux") if "linux" in cj or "linux" in wj else ("core", "android", "windows"):
        if name not in cj or name not in wj or any(j[name].get("conclusion") != "success" for j in (cj, wj)):
            raise ValueError(f"Both runs must contain a successful {name} job")
        yield (name, duration(cj[name]), duration(wj[name]))
        cs, ws = ({s["name"]: s for s in j[name]["steps"]} for j in (cj, wj))
        for step, item in cs.items():
            if step in ws and duration(item) is not None and duration(ws[step]) is not None:
                yield (f"  {step}", duration(item), duration(ws[step]))


def main():
    cold, warm = map(load, sys.argv[1:3])
    print(f"{'Job / step':58} {'Cold (s)':>10} {'Warm (s)':>10} {'Saved':>9}")
    for name, c, w in compare(cold, warm, "--running-warm" in sys.argv[3:]):
        saved = f"{100 * (c-w)/c:.1f}%" if c else "n/a"
        print(f"{name[:58]:58} {c:10.0f} {w:10.0f} {saved:>9}")


if __name__ == "__main__":
    main()
