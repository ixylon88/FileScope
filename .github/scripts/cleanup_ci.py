"""Preview old automatic CI runs. Only --apply can delete the IDs from the preview."""
import argparse
from datetime import datetime, timedelta, timezone
import json
import os
import subprocess

from release import api, endpoint, require

KEEP = timedelta(days=7)


def eligible(run, cutoff):
    # The Release workflow calls CI too. Check the caller and protect manual tag runs.
    if (run["path"] != ".github/workflows/ci.yml" or run["event"] not in ("push", "pull_request")
            or run["status"] != "completed" or datetime.fromisoformat(run["updated_at"]) >= cutoff):
        return False

    listing = api(f"actions/runs/{run['id']}/artifacts?per_page=100")
    return (len(listing["artifacts"]) == listing["total_count"]
            and all(a["expired"] is True for a in listing["artifacts"]))


def preview(cutoff):
    # Finish pagination before deleting anything. New pushes can shift page boundaries.
    seen = set()
    candidates = []
    page = 1
    while True:
        runs = api(f"actions/workflows/ci.yml/runs?per_page=100&page={page}")["workflow_runs"]
        for run in runs:
            number = run["id"]
            if number not in seen and eligible(run, cutoff):
                candidates.append(number)
            seen.add(number)
        if len(runs) < 100:
            return candidates
        page += 1


def apply(candidates, cutoff):
    require(isinstance(candidates, list) and all(type(i) is int and i > 0 for i in candidates)
            and len(set(candidates)) == len(candidates), "Invalid CI run IDs")
    removed = []
    for number in candidates:
        path = f"actions/runs/{number}"
        run = api(path)
        if run["id"] != number or not eligible(run, cutoff):
            print(f"Skipped changed run {number}")
            continue
        subprocess.run(["gh", "api", "--method", "DELETE", endpoint(path)], check=True)
        print(f"Deleted CI run {number}")
        removed.append(number)
    return removed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true")
    args = parser.parse_args()
    cutoff = datetime.now(timezone.utc) - KEEP
    if args.apply:
        runs = apply(json.loads(os.environ["CANDIDATES"]), cutoff)
        label = "Deleted"
    else:
        runs = preview(cutoff)
        label = "Eligible"
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print(f"candidates={json.dumps(runs)}", file=output)

    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        print(f"### {label} CI runs ({len(runs)})\n", file=summary)
        for number in runs:
            url = f"https://github.com/{os.environ['GITHUB_REPOSITORY']}/actions/runs/{number}"
            print(f"- {number}" if args.apply else f"- [{number}]({url})", file=summary)


if __name__ == "__main__":
    main()
