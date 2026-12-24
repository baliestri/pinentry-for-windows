#!/usr/bin/env bash
# Print what the release workflows need to know about a component, as name=value lines.
set -euo pipefail

component="${1:-}"
version="${2:-}"
if [[ ! "$version" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo 'Expected vMAJOR.MINOR.PATCH.' >&2
  exit 1
fi

case "$component" in
  pfw)
    tag="$version"
    binary=pfw
    changelog=CHANGELOG.md
    nix_file=nix/pfw.nix
    # Scoop, the setup scripts and ubi read the latest release, so it is always one of pfw. For the same reason, main
    # holds what is released of pfw, and a release of a module does not touch it.
    latest=true
    updates_main=true
    tag_pattern='^v[0-9]'
    path_filter='GIT_CLIFF_EXCLUDE_PATH=src/modules/** tests/modules/**'
    ;;
  tunnel)
    module=PinentryForWindows.Module.Tunnel
    tag="tunnel/$version"
    binary=pfw-tunnel
    changelog="src/modules/$module/CHANGELOG.md"
    nix_file=nix/pfw-tunnel.nix
    latest=false
    updates_main=false
    tag_pattern='^tunnel/v[0-9]'
    path_filter="GIT_CLIFF_INCLUDE_PATH=src/modules/$module/** tests/modules/$module.Tests/**"
    ;;
  *)
    echo 'Unknown component. Expected pfw or tunnel.' >&2
    exit 1
    ;;
esac

cat << EOF
component=$component
version=${version#v}
tag=$tag
binary=$binary
changelog=$changelog
nix_file=$nix_file
latest=$latest
updates_main=$updates_main
tag_pattern=$tag_pattern
path_filter=$path_filter
EOF
