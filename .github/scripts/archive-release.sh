#!/usr/bin/env bash
set -euo pipefail

out=$(mktemp -d)
trap 'rm -rf -- "$out"' EXIT
cd "$out"

version=${TAG#v}
run_url="$GITHUB_SERVER_URL/$GH_REPO/actions/runs/$GITHUB_RUN_ID"
release_url="$GITHUB_SERVER_URL/$GH_REPO/releases/tag/$TAG"
download_url="$GITHUB_SERVER_URL/$GH_REPO/releases/download/$TAG"
reports_only=false
if [[ $GITHUB_EVENT_NAME == workflow_dispatch ]]; then reports_only=true; fi

# Distribution ZIPs are uploaded verbatim. Actions creates only the TRX archives.
artifacts=$(gh api "repos/$GH_REPO/actions/runs/$GITHUB_RUN_ID/artifacts?per_page=100")
collect() {
  local name=$1 file=$2 metadata id digest
  metadata=$(jq -er --arg name "$name" '
    [.artifacts[] | select(.name == $name and .expired == false)]
    | max_by(.id) | [.id, .digest] | @tsv' <<< "$artifacts")
  IFS=$'\t' read -r id digest <<< "$metadata"
  if ! [[ $id =~ ^[0-9]+$ && $digest =~ ^sha256:[0-9a-f]{64}$ ]]; then
    echo "::error::Missing archive or SHA-256 for $name." >&2
    return 1
  fi

  gh api "repos/$GH_REPO/actions/artifacts/$id/zip" > "$file"
  printf '%s  %s\n' "${digest#sha256:}" "$file" | sha256sum --check --status
}

products=(FileScope)
title=FileScope
if [[ ${DUPLICATE_FINDER:-} == true ]]; then
  products+=(DuplicateFinder)
  title='FileScope & DuplicateFinder'
fi

reports=()
for runtime in win-x64 win-arm64; do
  report="FileScope-$version-test-results-$runtime.zip"
  collect "FileScope-test-results-$runtime" "$report"
  reports+=("$report")

  if [[ $reports_only == false ]]; then
    for app in "${products[@]}"; do
      for mode in framework-dependent self-contained; do
        collect "$app-$runtime-$mode.zip" "$app-$version-$runtime-$mode.zip"
      done
    done
  fi
done

# Check the live tag again after the two Windows jobs and before writing to a release.
current=$(gh api "repos/$GH_REPO/commits/refs/tags/$TAG" --jq '.sha')
if [[ $current != "$SOURCE_SHA" ]]; then
  echo "::error::The release tag no longer points to the tested commit."
  exit 1
fi

if [[ $reports_only == true ]]; then
  assets=$(gh release view "$TAG" --json assets)
  for report in "${reports[@]}"; do
    # A published report is historical evidence. Fill gaps without replacing it.
    if ! jq -e --arg name "$report" 'any(.assets[]; .name == $name and .state == "uploaded")' <<< "$assets" >/dev/null; then
      gh release upload "$TAG" "$report"
    fi
  done
else
  sha256sum -- *.zip > SHA256SUMS
  marker="<!-- FileScope release run $GITHUB_RUN_ID at $SOURCE_SHA -->"
  if draft=$(gh release view "$TAG" --json isDraft,body); then
    if ! jq -e --arg marker "$marker" '.isDraft and (.body | contains($marker))' <<< "$draft" >/dev/null; then
      echo "::error::This run can only resume its own release draft."
      exit 1
    fi
  else
    prerelease=()
    if [[ $TAG == *-* ]]; then prerelease+=(--prerelease); fi
    {
      printf '%s\n\n' "$marker"
      printf 'Verified [source commit `%s`](%s/%s/commit/%s).\n\n' "${SOURCE_SHA:0:7}" "$GITHUB_SERVER_URL" "$GH_REPO" "$SOURCE_SHA"
      printf 'MSTest reports: [Windows x64](%s/%s) · [Windows ARM64](%s/%s).\n\n' "$download_url" "${reports[0]}" "$download_url" "${reports[1]}"
      printf '[Release workflow](%s) · [SHA-256 checksums](%s/SHA256SUMS)\n' "$run_url" "$download_url"
    } > notes.md
    gh release create "$TAG" --draft --verify-tag "${prerelease[@]}" --title "$title $version" --notes-file notes.md
  fi

  # A failed upload can be resumed with the same artifacts. Never overwrite a release file.
  release_id=$(gh release view "$TAG" --json databaseId --jq '.databaseId')
  assets=$(gh api "repos/$GH_REPO/releases/$release_id/assets?per_page=100")
  for file in *.zip SHA256SUMS; do
    if existing=$(jq -er --arg file "$file" '.[] | select(.name == $file) | .digest' <<< "$assets"); then
      actual=$(sha256sum -- "$file")
      if [[ $existing != "sha256:${actual%% *}" ]]; then
        echo "::error::The draft already contains different bytes for $file."
        exit 1
      fi
    else
      gh release upload "$TAG" "$file"
    fi
  done
fi

printf 'Verified [`%s`](%s/%s/commit/%s) on native Windows x64 and ARM64. [Release and TRX reports](%s).\n' \
  "$SOURCE_SHA" "$GITHUB_SERVER_URL" "$GH_REPO" "$SOURCE_SHA" "$release_url" >> "$GITHUB_STEP_SUMMARY"
