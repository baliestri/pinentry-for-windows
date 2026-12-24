#!/usr/bin/env bash
# Prepare an unpublished release tag and emit a GitHub Actions environment file.
set -euo pipefail

tag="${1:-}"
candidate="${2:-}"
component=pfw
if [[ "$tag" == */* ]]; then
  component="${tag%/*}"
fi
facts="$(bash "$(dirname -- "${BASH_SOURCE[0]}")/release-component.sh" "$component" "${tag##*/}")"
binary="$(sed -n 's/^binary=//p' <<< "$facts")"
version="$(sed -n 's/^version=//p' <<< "$facts")"
if [[ "$(sed -n 's/^tag=//p' <<< "$facts")" != "$tag" ]]; then
  echo 'Expected release tag vMAJOR.MINOR.PATCH or <module>/vMAJOR.MINOR.PATCH.' >&2
  exit 1
fi
if [[ ! "$candidate" =~ ^[0-9a-f]{40}$ ]] || [[ "$(git rev-parse HEAD)" != "$candidate" ]]; then
  echo 'Release checkout does not match the candidate commit.' >&2
  exit 1
fi
if git show-ref --verify --quiet "refs/tags/$tag"; then
  echo 'Release tag already exists; refusing to replace it.' >&2
  exit 1
fi

git tag "$tag" "$candidate"
git checkout --detach "refs/tags/$tag" > /dev/null
if [[ "$(git rev-parse HEAD)" != "$candidate" ]] ||
  [[ "$(git describe --tags --long --match "${tag%"$version"}[0-9]*")" != "$tag"-0-g* ]]; then
  echo 'Release tag or Git version does not match the candidate.' >&2
  exit 1
fi

# MSBuild imports ReleaseVersion from the environment; build/Versioning.targets turns it into the assembly versions.
printf 'RELEASE_COMPONENT=%s\nRELEASE_BINARY=%s\nRELEASE_VERSION=%s\nReleaseVersion=%s\n' \
  "$component" "$binary" "$version" "$version"
