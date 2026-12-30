"""Exercise CI retention with a simulated Actions API and no external side effects."""
from datetime import datetime, timedelta, timezone
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import cleanup_ci as ci


CUTOFF = datetime(2026, 12, 1, tzinfo=timezone.utc)


def run(number, **changes):
    return {"id": number, "path": ".github/workflows/ci.yml", "event": "pull_request",
            "status": "completed", "updated_at": (CUTOFF - timedelta(seconds=1)).isoformat(), **changes}


class CleanupTests(unittest.TestCase):
    def setUp(self):
        self.api = self.enterContext(patch("cleanup_ci.api"))
        self.delete = self.enterContext(patch("cleanup_ci.subprocess.run"))
        self.enterContext(patch.dict(os.environ, GITHUB_REPOSITORY="owner/repo"))
        self.empty = {"total_count": 0, "artifacts": []}

    def test_only_old_completed_automatic_ci_runs(self):
        self.api.return_value = self.empty
        for changes in ({"event": "workflow_dispatch"}, {"path": ".github/workflows/release.yml"},
                        {"path": ".github/workflows/cleanup.yml"}, {"status": "queued"},
                        {"status": "in_progress"}, {"updated_at": CUTOFF.isoformat()},
                        {"updated_at": (CUTOFF + timedelta(days=1)).isoformat()}):
            with self.subTest(changes=changes):
                self.assertFalse(ci.eligible(run(1, **changes), CUTOFF))
        self.api.assert_not_called()
        self.assertTrue(ci.eligible(run(1), CUTOFF))
        self.assertTrue(ci.eligible(run(2, event="push"), CUTOFF))

    def test_keep_live_artifacts_and_incomplete_listings(self):
        self.api.return_value = {"total_count": 2, "artifacts": [{"expired": True}]}
        self.assertFalse(ci.eligible(run(1), CUTOFF))
        self.api.return_value["artifacts"].append({"expired": False})
        self.assertFalse(ci.eligible(run(1), CUTOFF))
        self.api.return_value["artifacts"][1]["expired"] = True
        self.assertTrue(ci.eligible(run(1), CUTOFF))

    def test_preview_paginates_without_deleting_and_deduplicates(self):
        pages = {
            "actions/workflows/ci.yml/runs?per_page=100&page=1":
                {"workflow_runs": [run(i, status="queued") for i in range(1, 100)] + [run(100)]},
            "actions/workflows/ci.yml/runs?per_page=100&page=2": {"workflow_runs": [run(100), run(101)]},
            "actions/runs/100/artifacts?per_page=100": self.empty,
            "actions/runs/101/artifacts?per_page=100": self.empty,
        }
        self.api.side_effect = pages.__getitem__
        with tempfile.TemporaryDirectory() as folder:
            out, summary = Path(folder) / "outputs", Path(folder) / "summary"
            with patch.dict(os.environ, GITHUB_OUTPUT=str(out), GITHUB_STEP_SUMMARY=str(summary)), \
                    patch("sys.argv", ["cleanup_ci.py"]), patch("cleanup_ci.datetime", wraps=datetime) as clock:
                clock.now.return_value = CUTOFF + timedelta(days=7)
                ci.main()
            self.assertEqual("candidates=[100, 101]\n", out.read_text())
            self.assertIn("Eligible CI runs (2)", summary.read_text())
        self.delete.assert_not_called()

    def test_apply_rechecks_pending_ids_and_never_targets_other_workflows(self):
        self.api.side_effect = {
            "actions/runs/1": run(1, status="in_progress"),
            "actions/runs/2": run(2, path=".github/workflows/release.yml"),
            "actions/runs/3": run(3),
            "actions/runs/3/artifacts?per_page=100": {"total_count": 1, "artifacts": [{"expired": False}]},
            "actions/runs/4": run(4),
            "actions/runs/4/artifacts?per_page=100": self.empty,
            "actions/runs/5": run(5, updated_at=CUTOFF.isoformat()),
            "actions/runs/6": run(7),
        }.__getitem__
        self.assertEqual([4], ci.apply([1, 2, 3, 4, 5, 6], CUTOFF))
        self.delete.assert_called_once_with(
            ["gh", "api", "--method", "DELETE", "repos/owner/repo/actions/runs/4"], check=True)

    def test_invalid_plan_stops_before_api_access(self):
        for candidates in (None, {}, [1, 1], [1, 0], [1, True], [1, "2"]):
            with self.subTest(candidates=candidates), self.assertRaises(ValueError):
                ci.apply(candidates, CUTOFF)
        self.api.assert_not_called()
        self.delete.assert_not_called()
