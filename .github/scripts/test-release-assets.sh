#!/usr/bin/env bash
# Exercises the description of each component and the files of a release, with made-up binaries.
set -euo pipefail

scripts="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
root="$(mktemp -d)"
trap 'rm -rf -- "$root"' EXIT

fact() {
  bash "$scripts/release-component.sh" "$1" v1.2.3 | sed -n "s/^$2=//p"
}

expect_failure() {
  if "$@" > /dev/null 2>&1; then
    echo "Unexpectedly accepted: $*" >&2
    exit 1
  fi
}

write_binaries() {
  local directory="$1" binary="$2" suffix
  mkdir -p "$directory"
  for suffix in windows-x86_64.exe windows-aarch64.exe linux-x86_64 linux-aarch64; do
    printf '%s %s\n' "$binary" "$suffix" > "$directory/$binary-$suffix"
  done
}

[[ "$(fact pfw tag)" == v1.2.3 ]]
[[ "$(fact tunnel tag)" == tunnel/v1.2.3 ]]
# Only a release of pfw may become the latest one or change main.
[[ "$(fact pfw latest)" == true && "$(fact pfw updates_main)" == true ]]
[[ "$(fact tunnel latest)" == false && "$(fact tunnel updates_main)" == false ]]
[[ v1.2.3 =~ $(fact pfw tag_pattern) && ! tunnel/v1.2.3 =~ $(fact pfw tag_pattern) ]]
[[ tunnel/v1.2.3 =~ $(fact tunnel tag_pattern) && ! v1.2.3 =~ $(fact tunnel tag_pattern) ]]
expect_failure bash "$scripts/release-component.sh" other v1.2.3
expect_failure bash "$scripts/release-component.sh" tunnel 1.2.3
expect_failure bash "$scripts/release-component.sh" tunnel tunnel/v1.2.3

write_binaries "$root/pfw" pfw
bash "$scripts/assemble-release.sh" pfw v1.2.3 "$root/pfw"
[[ ! -e "$root/pfw/module.json" ]]
[[ "$(wc -l < "$root/pfw/SHA256SUMS.txt")" -eq 4 ]]
(cd "$root/pfw" && sha256sum --check --strict --quiet SHA256SUMS.txt)

write_binaries "$root/tunnel" pfw-tunnel
bash "$scripts/assemble-release.sh" tunnel v1.2.3 "$root/tunnel"
[[ "$(wc -l < "$root/tunnel/SHA256SUMS.txt")" -eq 5 ]]
(cd "$root/tunnel" && sha256sum --check --strict --quiet SHA256SUMS.txt)
jq -e '.name == "tunnel" and .version == "1.2.3" and (.contractVersion | type) == "number"
  and (.assets | keys) == ["linux-arm64", "linux-x64", "win-arm64", "win-x64"]' "$root/tunnel/module.json" > /dev/null
[[ "$(grep -c '__' "$root/tunnel/module.json")" -eq 0 ]]
(cd "$root/tunnel" && jq -r '.assets[] | "\(.sha256)  \(.file)"' module.json | sha256sum --check --strict --quiet -)
[[ "$(jq -r '.assets["win-arm64"].file' "$root/tunnel/module.json")" == pfw-tunnel-windows-aarch64.exe ]]

write_binaries "$root/wrong" pfw
expect_failure bash "$scripts/assemble-release.sh" tunnel v1.2.3 "$root/wrong"
write_binaries "$root/extra" pfw-tunnel
touch "$root/extra/unexpected"
expect_failure bash "$scripts/assemble-release.sh" tunnel v1.2.3 "$root/extra"
write_binaries "$root/empty" pfw-tunnel
: > "$root/empty/pfw-tunnel-linux-x86_64"
expect_failure bash "$scripts/assemble-release.sh" tunnel v1.2.3 "$root/empty"

echo 'Release file checks passed.'
