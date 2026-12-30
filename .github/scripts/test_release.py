"""Offline release checks. No token, repository writes or Windows build required."""
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

import release

SHA = "a" * 40
RC = "v1.2.0-rc.1"
STABLE = "v1.2.0"


def archive(files):
    stream = BytesIO()
    with ZipFile(stream, "w") as out:
        for name, data in files.items():
            out.writestr(name, data)
    return stream.getvalue()


def metadata(name, data):
    return {"name": name, "state": "uploaded", "size": len(data),
            "digest": "sha256:" + sha256(data).hexdigest()}


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)
        env = dict(GITHUB_REPOSITORY="owner/repo", GITHUB_RUN_ID="42", GITHUB_SHA=SHA,
                   DEFAULT_BRANCH="dev", GITHUB_REF="refs/heads/master", GITHUB_EVENT_NAME="workflow_dispatch",
                   SOURCE_SHA=SHA, TAG=RC, OPERATION="draft", GH_TOKEN="test",
                   GITHUB_OUTPUT=str(self.directory / "outputs"), GITHUB_STEP_SUMMARY=str(self.directory / "summary"))
        self.enterContext(patch.dict(os.environ, env, clear=True))
        self.commit = {"sha": SHA, "commit": {"verification": {"verified": True}}}
        self.master = SHA
        self.releases = []
        self.posted = []
        self.artifacts = []
        self.data = {}
        self.run = self.enterContext(patch("release.subprocess.run", side_effect=self.download))
        self.enterContext(patch("release.api", side_effect=self.api))
        self.connection = self.enterContext(patch("release.http.client.HTTPSConnection")).return_value
        self.connection.request.side_effect = self.upload

    def api(self, path, body=None):
        if body is not None:
            self.assertEqual("releases", path)
            self.assertTrue(body["draft"])
            self.posted.append(body)
            draft = dict(body, id=77, assets=[], html_url="https://github.com/owner/repo/releases/77")
            self.releases.append(draft)
            return draft
        if path == f"commits/refs/tags/{os.environ['TAG']}":
            return self.commit
        if path == "git/ref/heads/master":
            return {"object": {"sha": self.master}}
        if path == "releases?per_page=100&page=1":
            return self.releases
        if path in ("releases/77", f"releases/tags/{os.environ['TAG']}"):
            return self.releases[0]
        if path == "actions/runs/42/artifacts?per_page=100":
            return {"artifacts": self.artifacts, "total_count": len(self.artifacts)}
        self.fail(f"Unexpected API call: {path}")

    def download(self, command, *, check, stdout=None):
        self.assertTrue(check)
        if command[:3] == ["gh", "release", "verify"]:
            return
        self.assertEqual(["gh", "api"], command[:2])
        stdout.write(self.data[command[2]])

    def upload(self, method, path, stream, headers):
        self.assertEqual("POST", method)
        self.assertTrue(path.startswith("/repos/owner/repo/releases/77/assets?name="))
        data = stream.read()
        self.assertEqual(len(data), int(headers["Content-Length"]))
        asset = metadata(path.split("?name=")[1], data)
        self.releases[0]["assets"].append(asset)
        response = BytesIO(json.dumps(asset).encode())
        response.status = 201
        self.connection.getresponse.return_value = response

    def artifact(self, name, data):
        number = len(self.artifacts) + 1
        self.artifacts.append(dict(metadata(name, data), id=number, expired=False))
        self.data[f"repos/owner/repo/actions/artifacts/{number}/zip"] = data

    def stage(self, tag=RC, commit=SHA):
        for runtime in ("win-x64", "win-arm64"):
            files = {}
            lines = [f"Commit {commit}", f"Runtime {runtime}", "SDK 10.0.405",
                     f"FileScopeCrashDiagnostics {tag == RC}"]
            for app in ("FileScope", "DuplicateFinder"):
                lines.append(f"{app} {tag[1:]}")
                for mode in ("framework-dependent", "self-contained"):
                    name = f"{app}-{runtime}-{mode}.zip"
                    package = archive({"test.txt": name})
                    self.artifact(name, package)
                    record = f"{sha256(package).hexdigest()}  {name}"
                    lines.append(record)
                    files[name + ".sha256"] = record + "\n"
                    files[name + ".files.sha256"] = "checksums"
                    files[name + ".inputs.txt"] = "inputs"
            files[f"{runtime}-comparison.txt"] = "\r\n".join(lines)
            self.artifact(f"FileScope-reproducibility-{runtime}", archive(files))
            self.artifact(f"FileScope-test-results-{runtime}", archive({"report.trx": "<TestRun/>"}))

    def step(self, step):
        with patch("sys.argv", ["release.py", step]):
            release.main()

    def test_wrong_ref_tag_commit_or_signature_stops_before_writes(self):
        for values in ({"TAG": "v1.2"}, {"TAG": "v1.2.0-rc.01"}, {"TAG": "v1.2.0\n"},
                       {"GITHUB_REF": "refs/heads/dev"}, {"GITHUB_EVENT_NAME": "push"},
                       {"GITHUB_SHA": "b" * 40}, {"SOURCE_SHA": "c" * 40}):
            with self.subTest(values=values), patch.dict(os.environ, values), self.assertRaises(ValueError):
                self.step("draft")
        self.commit["commit"]["verification"]["verified"] = False
        with self.assertRaisesRegex(ValueError, "Verified"):
            self.step("source")
        self.assertFalse(self.posted)
        self.run.assert_not_called()

    def test_moved_master_or_tag_after_build_blocks_drafting(self):
        self.stage()
        files, _ = release.collect(self.directory, RC, SHA)
        self.master = "b" * 40
        with self.assertRaisesRegex(ValueError, "master"):
            release.prepare_draft(RC, SHA, files)
        self.master = SHA
        self.commit["sha"] = "c" * 40
        with self.assertRaisesRegex(ValueError, "master"):
            release.prepare_draft(RC, SHA, files)
        self.assertFalse(self.posted)

    def test_read_only_recheck_for_legacy_and_immutable_releases(self):
        os.environ.update(GITHUB_REF="refs/heads/dev", OPERATION="recheck")
        self.commit["commit"]["verification"]["verified"] = False
        self.releases = [{"tag_name": RC, "draft": False, "immutable": False}]
        self.step("source")
        self.run.assert_not_called()
        self.releases[0]["immutable"] = True
        self.step("source")
        self.run.assert_called_once_with(["gh", "release", "verify", RC, "--repo", "owner/repo"], check=True)
        with self.assertRaises(ValueError):
            self.step("draft")
        self.releases[0]["draft"] = True
        with self.assertRaises(ValueError):
            self.step("source")
        self.assertFalse(self.posted)
        self.connection.request.assert_not_called()

    def test_exact_rc_assets_and_safe_retry(self):
        self.stage()
        self.step("source")
        self.assertEqual(f"sha={SHA}\n", (self.directory / "outputs").read_text())
        self.step("draft")
        draft = self.releases[0]
        self.assertTrue(draft["prerelease"])
        self.assertEqual(SHA, draft["target_commitish"])
        self.assertNotIn("/actions/runs/", draft["body"])
        expected = {a["name"].replace("-", f"-{RC[1:]}-", 1) + ("" if a["name"].endswith(".zip") else ".zip"):
                    a["digest"] for a in self.artifacts}
        sums = "".join(f"{expected[name][7:]}  {name}\n" for name in sorted(expected))
        expected["SHA256SUMS"] = "sha256:" + sha256(sums.encode()).hexdigest()
        self.assertEqual(13, len(expected))
        self.assertEqual(expected, {asset["name"]: asset["digest"] for asset in draft["assets"]})
        draft["assets"].pop()
        self.step("draft")
        self.assertEqual(1, len(self.posted))
        self.assertEqual(14, self.connection.request.call_count)
        self.assertIn("13 verified assets", (self.directory / "summary").read_text())

    def test_stable_release_is_a_draft_and_never_a_prerelease(self):
        os.environ["TAG"] = STABLE
        self.stage(STABLE)
        self.step("draft")
        self.assertFalse(self.posted[0]["prerelease"])
        self.assertEqual(STABLE, self.posted[0]["tag_name"])

    def test_only_verified_staging_ids_from_this_run_are_removed(self):
        self.stage()
        self.step("draft")
        key, value = (self.directory / "outputs").read_text().strip().split("=", 1)
        self.assertEqual("staged", key)
        self.assertEqual({a["name"]: a["id"] for a in self.artifacts}, json.loads(value))
        os.environ["VERIFIED_ARTIFACTS"] = value
        self.artifacts[0]["id"] = 101  # replacement with the same name
        self.artifacts[1]["expired"] = True
        self.artifacts[2]["name"] = "unrelated"
        self.artifact("another-report", b"unrelated")
        self.run.reset_mock()
        self.run.side_effect = None
        self.step("cleanup")
        self.assertEqual([["gh", "api", "--method", "DELETE", f"repos/owner/repo/actions/artifacts/{i}"]
                          for i in range(4, 13)], [call.args[0] for call in self.run.call_args_list])
        self.assertEqual(13, len(self.releases[0]["assets"]))
        self.artifacts.clear()
        self.run.reset_mock()
        self.step("cleanup")
        self.run.assert_not_called()

    def test_failed_verification_never_outputs_artifacts_for_cleanup(self):
        self.stage()
        with patch("release.upload", side_effect=lambda _, f: metadata(f.name, f.read_bytes())):
            with self.assertRaisesRegex(ValueError, "Missing release assets"):
                self.step("draft")
        self.assertFalse((self.directory / "outputs").exists())
        self.run.reset_mock()
        with patch.dict(os.environ, VERIFIED_ARTIFACTS="{}"), self.assertRaises(ValueError):
            self.step("cleanup")
        with patch.dict(os.environ, GITHUB_REF="refs/heads/dev", OPERATION="recheck"):
            self.releases[0]["draft"] = False
            with self.assertRaisesRegex(ValueError, "tested draft"):
                self.step("cleanup")
        self.run.assert_not_called()

    def test_published_release_or_foreign_draft_blocks_writes(self):
        for draft in (False, True):
            self.releases = [{"tag_name": RC, "draft": draft, "prerelease": True, "body": "another run"}]
            with self.assertRaises(ValueError):
                self.step("source")
        self.assertFalse(self.posted)
        self.connection.request.assert_not_called()

    def test_missing_ambiguous_or_corrupt_artifact_stops_before_writes(self):
        self.stage()
        first = self.artifacts[0]
        self.artifacts.append(first)
        with self.assertRaisesRegex(ValueError, "exactly one"):
            self.step("draft")
        self.artifacts.pop()
        first["expired"] = True
        with self.assertRaisesRegex(ValueError, "exactly one"):
            self.step("draft")
        first.update(expired=False, digest="sha256:" + "0" * 64)
        with self.assertRaisesRegex(ValueError, "Download mismatch"):
            self.step("draft")
        self.assertFalse(self.posted)

    def test_wrong_rebuild_commit_blocks_all_uploads(self):
        self.stage(commit="b" * 40)
        with self.assertRaisesRegex(ValueError, "Wrong build"):
            self.step("draft")
        self.assertFalse(self.posted)

    def test_each_upload_requires_the_expected_name_state_size_and_digest(self):
        self.stage()
        for change in ({"name": "other.zip"}, {"size": 0}, {"state": "starter"}, {"digest": "wrong"}):
            self.releases.clear()
            with self.subTest(change=change), patch("release.upload") as send:
                send.side_effect = lambda _, f: dict(metadata(f.name, f.read_bytes()), **change)
                with self.assertRaisesRegex(ValueError, "verification failed"):
                    self.step("draft")
                send.assert_called_once()

    def test_incomplete_remote_listing_and_conflicting_retries_fail_closed(self):
        self.stage()
        with patch("release.upload", side_effect=lambda _, f: metadata(f.name, f.read_bytes())):
            with self.assertRaisesRegex(ValueError, "Missing release assets"):
                self.step("draft")
        assets = self.releases[0]["assets"]
        assets.append(metadata("extra.txt", b"unexpected"))
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            self.step("draft")
        assets[0] = metadata("SHA256SUMS", b"other")
        with self.assertRaisesRegex(ValueError, "verification failed"):
            self.step("draft")
        self.connection.request.assert_not_called()
