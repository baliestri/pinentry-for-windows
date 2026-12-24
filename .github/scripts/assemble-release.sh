#!/usr/bin/env bash
# Check the four binaries of a release and write the files published with them: module.json, for a module, and
# SHA256SUMS.txt. The checksums are those of the signed files, so this runs after signing.
set -euo pipefail

component="${1:-}"
version="${2:-}"
directory="${3:-}"
repo="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)"
facts="$(bash "$repo/.github/scripts/release-component.sh" "$component" "$version")"
binary="$(sed -n 's/^binary=//p' <<< "$facts")"

files=("$binary-windows-x86_64.exe" "$binary-windows-aarch64.exe" "$binary-linux-x86_64" "$binary-linux-aarch64")
if [[ "$(find "$directory" -mindepth 1 | wc -l)" -ne 4 ]]; then
  echo 'Expected exactly four release binaries.' >&2
  exit 1
fi
for file in "${files[@]}"; do
  if [[ ! -s "$directory/$file" ]]; then
    echo "Missing or empty release binary: $file" >&2
    exit 1
  fi
done

if [[ "$component" == tunnel ]]; then
  contract="$(sed -n 's/.*CURRENT = \([0-9][0-9]*\);.*/\1/p' "$repo/src/PinentryForWindows.Contracts/ContractVersion.cs")"
  sums=()
  for file in "${files[@]}"; do
    sums+=("$(sha256sum "$directory/$file" | cut -d ' ' -f 1)")
  done
  jq --arg version "${version#v}" --argjson contract "$contract" --args '
    .version = $version
    | .contractVersion = $contract
    | .assets = {
        "win-x64": { file: $ARGS.positional[0], sha256: $ARGS.positional[4] },
        "win-arm64": { file: $ARGS.positional[1], sha256: $ARGS.positional[5] },
        "linux-x64": { file: $ARGS.positional[2], sha256: $ARGS.positional[6] },
        "linux-arm64": { file: $ARGS.positional[3], sha256: $ARGS.positional[7] }
      }
  ' "${files[@]}" "${sums[@]}" < "$repo/src/modules/PinentryForWindows.Module.Tunnel/module.template.json" \
    > "$directory/module.json"
  files+=(module.json)
fi

(cd "$directory" && LC_ALL=C sha256sum "${files[@]}" > SHA256SUMS.txt)
