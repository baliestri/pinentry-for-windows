#!/usr/bin/env bash
# Exercises release preparation in a disposable shallow clone without tags.
set -euo pipefail

repo="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)"
prepare="$repo/.github/scripts/prepare-release-build.sh"
root="$(mktemp -d)"
trap 'rm -rf -- "$root"' EXIT

mkdir "$root/source"
git -C "$root/source" init -q
git -C "$root/source" config user.name 'Release version test'
git -C "$root/source" config user.email 'release-version@invalid.test'
cat > "$root/source/VersionFixture.csproj" << 'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <Import Project="$(VersionTargetsPath)" Condition="'$(VersionTargetsPath)' != ''" />
</Project>
EOF
cat > "$root/source/Program.cs" << 'EOF'
using System;
using System.Diagnostics;
using System.Reflection;

var assembly = Assembly.GetExecutingAssembly();
Console.WriteLine($"{assembly.GetName().Version}|{FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion}");
EOF
# Keep build outputs out of the fixture's commits.
printf 'bin/\nobj/\n' > "$root/source/.gitignore"
git -C "$root/source" add .
git -C "$root/source" commit -qm 'Initial fixture'
git -C "$root/source" tag v2.0.0
git -C "$root/source" commit --allow-empty -qm 'Release candidate'
candidate="$(git -C "$root/source" rev-parse HEAD)"
git clone -q --no-local --depth 1 --no-tags "$root/source" "$root/checkout"
cd "$root/checkout"

[[ "$(git rev-parse --is-shallow-repository)" == true ]]
[[ -z "$(git tag --list)" ]]

expect_failure() {
  if bash "$prepare" "$1" "$2" > "$root/rejected-env" 2> "$root/rejected-log"; then
    echo "Unexpectedly accepted release tag '$1' and commit '$2'." >&2
    exit 1
  fi
  [[ ! -s "$root/rejected-env" ]]
}

expect_failure '' "$candidate"
expect_failure 'v2.1.0-beta' "$candidate"
expect_failure $'v2.1.0\nReleaseVersion=99.0.0' "$candidate"
expect_failure 'other/v2.1.0' "$candidate"
expect_failure 'tunnel/2.1.0' "$candidate"
expect_failure 'pfw/v2.1.0' "$candidate"
expect_failure 'v2.1.0' '0000000000000000000000000000000000000000'
[[ -z "$(git tag --list)" ]]

bash "$prepare" v2.1.0 "$candidate" > "$root/github-env"
[[ "$(git rev-parse 'refs/tags/v2.1.0^{commit}')" == "$candidate" ]]
[[ "$(git describe --tags --long --match 'v*')" == v2.1.0-0-g* ]]
if git symbolic-ref -q HEAD; then
  echo 'Release build must use a detached tag checkout.' >&2
  exit 1
fi
[[ -z "$(git -C "$root/source" tag --list v2.1.0)" ]]
expect_failure 'v2.1.0' "$candidate"

[[ "$(cat "$root/github-env")" == $'RELEASE_COMPONENT=pfw\nRELEASE_BINARY=pfw\nRELEASE_VERSION=2.1.0\nReleaseVersion=2.1.0' ]]

# A module has its own tags, even on the commit of another release.
bash "$prepare" tunnel/v1.0.0 "$candidate" > "$root/module-env"
[[ "$(cat "$root/module-env")" == $'RELEASE_COMPONENT=tunnel\nRELEASE_BINARY=pfw-tunnel\nRELEASE_VERSION=1.0.0\nReleaseVersion=1.0.0' ]]
[[ "$(git describe --tags --long --match 'tunnel/v*')" == tunnel/v1.0.0-0-g* ]]

# Consume exactly the environment file that the workflow supplies to later steps.
set -a
# shellcheck source=/dev/null # The file is written by prepare-release-build.sh during this test.
source "$root/github-env"
set +a
[[ "$RELEASE_VERSION" == 2.1.0 ]]
# shellcheck disable=SC2154 # ReleaseVersion comes from the sourced environment file above.
[[ "$ReleaseVersion" == 2.1.0 ]]

targets="$repo/build/Versioning.targets"
if command -v cygpath > /dev/null 2>&1; then
  targets="$(cygpath -w "$targets")"
fi

write_fixture() {
  local dir="$1" prefix="$2"
  mkdir -p "$dir"
  cat > "$dir/VersionFixture.csproj" << EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <VersionTagPrefix>$prefix</VersionTagPrefix>
  </PropertyGroup>
  <Import Project="$targets" />
</Project>
EOF
  cat > "$dir/Program.cs" << 'EOF'
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

var assembly = Assembly.GetExecutingAssembly();
var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
var sha = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(static m => m.Key == "CommitSha").Value;
Console.WriteLine($"{assembly.GetName().Version}|{FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion}|{informational}|{sha}");
EOF
}

check_version() {
  local dir="$1" expected="$2"
  shift 2
  if ! dotnet build "$dir/VersionFixture.csproj" -c Release --nologo "$@" > "$root/build.log" 2>&1; then
    cat "$root/build.log" >&2
    exit 1
  fi
  local actual
  actual="$(dotnet "$dir/bin/Release/net10.0/VersionFixture.dll" | tr -d '\r')"
  if [[ ! "$actual" =~ $expected ]]; then
    echo "Wrong version in $dir: $actual (expected /$expected/)" >&2
    exit 1
  fi
}

# Release build: the workflow environment supplies ReleaseVersion.
write_fixture "$root/checkout/release" v
check_version "$root/checkout/release" '^2\.1\.0\.0\|2\.1\.0\.0\|2\.1\.0\|[0-9a-f]{7,}$'

# Local builds derive the version from the tag with the project's prefix and ignore other components.
unset ReleaseVersion RELEASE_VERSION
git -C "$root/source" tag tunnel/v1.4.0
git -C "$root/source" commit --allow-empty -qm 'After both tags'
write_fixture "$root/source/core" v
check_version "$root/source/core" '^2\.0\.0\.0\|2\.0\.0\.0\|2\.0\.0\+2\.g[0-9a-f]{7,}\|[0-9a-f]{7,}$'
write_fixture "$root/source/tunnel" tunnel/v
check_version "$root/source/tunnel" '^1\.4\.0\.0\|1\.4\.0\.0\|1\.4\.0\+1\.g[0-9a-f]{7,}\|[0-9a-f]{7,}$'

# Without a matching tag the build is a development build, never a guessed release.
write_fixture "$root/source/other" other/v
check_version "$root/source/other" '^0\.0\.0\.0\|0\.0\.0\.0\|0\.0\.0-dev\|[0-9a-f]{7,}$'

# A malformed release version is rejected instead of being written into the binaries.
if dotnet build "$root/source/core/VersionFixture.csproj" -c Release --nologo -p:ReleaseVersion=3.0 > "$root/build.log" 2>&1; then
  echo 'Accepted ReleaseVersion that is not MAJOR.MINOR.PATCH.' >&2
  exit 1
fi
grep -q 'ReleaseVersion must be MAJOR.MINOR.PATCH.' "$root/build.log"

echo 'Release version regression checks passed.'
