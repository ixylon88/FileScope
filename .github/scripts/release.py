"""Prepare a FileScope release draft, or recheck a published tag without writing."""
import argparse
import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
from zipfile import ZipFile

RUNTIMES = ("win-x64", "win-arm64")
PRODUCTS = ("FileScope", "DuplicateFinder")
MODES = ("framework-dependent", "self-contained")
NUMBER = r"(?:0|[1-9][0-9]*)"
IDENTIFIER = rf"(?:{NUMBER}|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)"
TAG = re.compile(rf"v{NUMBER}\.{NUMBER}\.{NUMBER}(?:-{IDENTIFIER}(?:\.{IDENTIFIER})*)?")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def endpoint(path):
    return f"repos/{os.environ['GITHUB_REPOSITORY']}/{path}"


def api(path, body=None):
    command = ["gh", "api", endpoint(path)]
    data = None
    if body is not None:
        command += ["--method", "POST", "--input", "-"]
        data = json.dumps(body).encode()
    return json.loads(subprocess.check_output(command, input=data))


def upload(release_id, file):
    # The release ID selects the checked draft even if another tag appears.
    connection = http.client.HTTPSConnection("uploads.github.com", timeout=180)
    headers = {"Authorization": "Bearer " + os.environ["GH_TOKEN"],
               "User-Agent": "FileScope-Release", "Content-Length": str(file.stat().st_size),
               "Content-Type": "application/zip" if file.suffix == ".zip" else "text/plain"}
    try:
        path = endpoint(f"releases/{release_id}/assets?name={file.name}")
        with file.open("rb") as stream:
            connection.request("POST", "/" + path, stream, headers)
        response = connection.getresponse()
        require(response.status == 201, f"Upload failed for {file.name} (HTTP {response.status})")
        return json.load(response)
    finally:
        connection.close()


def source(tag, operation):
    require(TAG.fullmatch(tag), "Expected an existing version tag such as v1.2.0 or v1.2.0-rc.1")
    require(os.environ["GITHUB_EVENT_NAME"] == "workflow_dispatch", "Manual dispatch required")
    require(operation in ("draft", "recheck"), "Unknown release operation")
    branch = "master" if operation == "draft" else os.environ["DEFAULT_BRANCH"]
    require(os.environ["GITHUB_REF"] == f"refs/heads/{branch}", f"Select {branch} for {operation}")

    # The commits endpoint resolves annotated and lightweight tags to their commit.
    commit = api(f"commits/refs/tags/{tag}")
    sha = commit["sha"]
    require(re.fullmatch("[0-9a-f]{40}", sha), "Invalid release commit")
    if operation == "draft":
        require(sha == os.environ["GITHUB_SHA"] == api("git/ref/heads/master")["object"]["sha"],
                "The version tag, dispatch commit and current master must match")
        require(commit["commit"]["verification"]["verified"] is True, "A Verified commit is required")
    else:
        release = api(f"releases/tags/{tag}")
        require(release["tag_name"] == tag and release["draft"] is False, "Expected a published release")
        if release.get("immutable"):
            subprocess.run(["gh", "release", "verify", tag, "--repo", os.environ["GITHUB_REPOSITORY"]],
                           check=True)
    return sha


def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def current_artifacts():
    run = os.environ["GITHUB_RUN_ID"]
    listing = api(f"actions/runs/{run}/artifacts?per_page=100")
    require(len(listing["artifacts"]) == listing["total_count"], "Incomplete artifact listing")
    return listing["artifacts"]


def download(artifacts, name, file):
    matches = [item for item in artifacts if item["name"] == name and not item["expired"]]
    require(len(matches) == 1, f"Expected exactly one current artifact for {name}")
    item = matches[0]
    with file.open("wb") as stream:
        subprocess.run(["gh", "api", endpoint(f"actions/artifacts/{item['id']}/zip")],
                       stdout=stream, check=True)
    checksum = digest(file)
    require(f"sha256:{checksum}" == item["digest"], f"Download mismatch for {name}")
    return checksum, item["id"]


def check_report(report, runtime, tag, sha, packages):
    # Match the independent Windows rebuild to these four exact distribution ZIPs.
    with ZipFile(report) as archive:
        lines = archive.read(f"{runtime}-comparison.txt").decode("utf-8-sig").splitlines()
        expected = [f"Commit {sha}", f"Runtime {runtime}", f"FileScopeCrashDiagnostics {'-' in tag}"]
        expected += [f"{app} {tag[1:]}" for app in PRODUCTS]
        require(all(line in lines for line in expected), f"Wrong build in {report.name}")
        for name, checksum in packages.items():
            record = f"{checksum}  {name}"
            require(record in lines and archive.read(name + ".sha256").decode().strip() == record,
                    f"Comparison mismatch for {name}")
            for suffix in (".inputs.txt", ".files.sha256"):
                require(archive.getinfo(name + suffix).file_size > 0, f"Missing evidence for {name}")


def collect(directory, tag, sha):
    artifacts = current_artifacts()
    version = tag[1:]
    checksums, staged = {}, {}
    for runtime in RUNTIMES:
        packages = {}
        for app in PRODUCTS:
            for mode in MODES:
                name = f"{app}-{runtime}-{mode}.zip"
                file = directory / f"{app}-{version}-{runtime}-{mode}.zip"
                checksums[file], staged[name] = download(artifacts, name, file)
                packages[name] = checksums[file]
        for kind in ("test-results", "reproducibility"):
            name = f"FileScope-{kind}-{runtime}"
            file = directory / f"FileScope-{version}-{kind}-{runtime}.zip"
            checksums[file], staged[name] = download(artifacts, name, file)
            if kind == "reproducibility":
                check_report(file, runtime, tag, sha, packages)
            else:
                with ZipFile(file) as reports:
                    require(any(name.endswith(".trx") for name in reports.namelist()), f"No tests in {file.name}")

    sums = directory / "SHA256SUMS"
    sums.write_text("".join(f"{checksums[f]}  {f.name}\n" for f in sorted(checksums)), encoding="ascii")
    checksums[sums] = digest(sums)
    return checksums, staged


def cleanup_staging(staged):
    # A retry may find fewer artifacts. Never follow a name to a replacement ID.
    require(isinstance(staged, dict) and len(staged) == 12
            and all(type(i) is int and i > 0 for i in staged.values())
            and len(set(staged.values())) == 12, "Invalid verified artifact list")
    for item in current_artifacts():
        name, number = item["name"], item["id"]
        if staged.get(name) == number and not item["expired"]:
            subprocess.run(["gh", "api", "--method", "DELETE", endpoint(f"actions/artifacts/{number}")],
                           check=True)
            print(f"Removed temporary Actions artifact {number} ({name})")


def marker(sha):
    return f"<!-- FileScope release run {os.environ['GITHUB_RUN_ID']} at {sha} -->"


def check_draft(release, tag, sha):
    require(release["tag_name"] == tag and release["draft"] is True
            and release["prerelease"] == ("-" in tag) and marker(sha) in (release["body"] or ""),
            "Only an unpublished draft from this run and commit can be resumed")


def find_draft(tag, sha):
    page = 1
    while True:
        releases = api(f"releases?per_page=100&page={page}")
        for release in releases:
            if release["tag_name"] == tag:
                check_draft(release, tag, sha)
                return release
        if len(releases) < 100:
            return None
        page += 1


def create_draft(tag, sha):
    repo = f"https://github.com/{os.environ['GITHUB_REPOSITORY']}"
    url = f"{repo}/releases/download/{tag}"
    version = tag[1:]
    notes = [marker(sha), f"Verified [source commit `{sha[:7]}`]({repo}/commit/{sha}).",
             f"[Build instructions]({repo}/blob/{sha}/docs/BUILD-RELEASE.md) · "
             f"[SHA-256 checksums]({url}/SHA256SUMS)"]
    for runtime in RUNTIMES:
        notes.append(f"**{runtime}** · [MSTest reports]({url}/FileScope-{version}-test-results-{runtime}.zip) · "
                     f"[Reproducibility report]({url}/FileScope-{version}-reproducibility-{runtime}.zip)")
    return api("releases", {"tag_name": tag, "target_commitish": sha, "draft": True,
                            "prerelease": "-" in tag, "name": f"FileScope & DuplicateFinder {version}",
                            "body": "\n\n".join(notes)})


def verify_asset(asset, file, checksum):
    require(asset["name"] == file.name and asset["state"] == "uploaded"
            and asset["size"] == file.stat().st_size and asset["digest"] == "sha256:" + checksum,
            f"Release asset verification failed for {file.name}")


def check_assets(release, checksums, *, complete):
    remaining = {file.name: file for file in checksums}
    for asset in release["assets"]:
        file = remaining.pop(asset["name"], None)
        require(file is not None, f"Unexpected or duplicate release asset: {asset['name']}")
        verify_asset(asset, file, checksums[file])
    require(not complete or not remaining, f"Missing release assets: {list(remaining)}")
    return remaining.values()


def prepare_draft(tag, sha, checksums):
    # Recheck the live refs with draft visibility immediately before the first write.
    require(sha == source(tag, "draft"), "The source changed during the Windows builds")
    release = find_draft(tag, sha) or create_draft(tag, sha)
    check_draft(release, tag, sha)
    release_id = release["id"]
    for file in check_assets(release, checksums, complete=False):
        verify_asset(upload(release_id, file), file, checksums[file])
        print(f"Verified {file.name}")

    final = api(f"releases/{release_id}")
    check_draft(final, tag, sha)
    check_assets(final, checksums, complete=True)
    require(source(tag, "draft") == sha, "Release source changed during upload")
    return final["html_url"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("step", choices=("source", "draft", "cleanup"))
    step = parser.parse_args().step
    tag = os.environ["TAG"]
    operation = os.environ["OPERATION"]
    sha = source(tag, operation)
    if step == "source":
        if operation == "draft":
            find_draft(tag, sha)
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print(f"sha={sha}", file=output)
        print(f"{operation}: {tag} at {sha}")
        return

    require(operation == "draft" and sha == os.environ["SOURCE_SHA"], "Expected the tested draft commit")
    if step == "cleanup":
        cleanup_staging(json.loads(os.environ["VERIFIED_ARTIFACTS"]))
        return

    with tempfile.TemporaryDirectory() as folder:
        checksums, staged = collect(Path(folder), tag, sha)
        url = prepare_draft(tag, sha, checksums)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"staged={json.dumps(staged)}", file=output)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as output:
        print(f"[Review the draft]({url}) · {tag} · `{sha}` · {len(checksums)} verified assets.\n\n"
              "Check release immutability, the version tag, license, downloads and notes before publishing.",
              file=output)


if __name__ == "__main__":
    main()
