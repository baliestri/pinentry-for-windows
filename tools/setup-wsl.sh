#!/usr/bin/env bash
set -euo pipefail

repo='baliestri/pinentry-for-windows'
setup_url='https://exec.baliestri.dev/pfw-setup-wsl.sh'
config_dir="${HOME}/.config/PinentryForWindows/relay"
bin_dir="${HOME}/.local/bin"
broker_certificate=''
activate=false
replace=false
uninstall=false
revoked_on_windows=false
renew=false
replace_broker=false

while (($#)); do
  case "$1" in
    --broker-certificate)
      broker_certificate="${2:?missing certificate path}"
      shift 2
      ;;
    --activate)
      activate=true; shift
      ;;
    --renew)
      renew=true; shift
      ;;
    --replace-broker)
      replace_broker=true; shift
      ;;
    --replace)
      replace=true; shift
      ;;
    --uninstall)
      uninstall=true; shift
      ;;
    --revoked-on-windows)
      revoked_on_windows=true; shift
      ;;
    *)
      printf 'Unknown option: %s\n' "$1" >&2; exit 2
      ;;
  esac
done

if "$revoked_on_windows" && ! "$uninstall"; then
  printf '%s\n' '--revoked-on-windows requires --uninstall.' >&2
  exit 2
fi

if "$replace_broker" && [[ -z "$broker_certificate" ]]; then
  printf '%s\n' '--replace-broker requires --broker-certificate.' >&2
  exit 2
fi

if "$uninstall" && { "$renew" || "$replace_broker"; }; then
  printf '%s\n' '--renew and --replace-broker cannot be combined with --uninstall.' >&2
  exit 2
fi

case "$(uname -m)" in
  x86_64) arch='x86_64' ;;
  aarch64) arch='aarch64' ;;
  *)
    printf 'Unsupported WSL architecture.\n' >&2; exit 1
    ;;
esac

asset="pfw-linux-${arch}"
installed="${bin_dir}/pfw"
# Releases before 3.0.0 installed the binary under its asset name; it is still recognized as ours.
legacy_installed="${bin_dir}/pfw-relay-linux-${arch}"

if "$uninstall"; then
  if command -v gpgconf > /dev/null 2>&1; then
    homedir="$(gpgconf --list-dirs homedir)"
    config="${homedir}/gpg-agent.conf"
    if [[ -f "$config" ]] && grep -Eq '^[[:space:]]*pinentry-program[[:space:]]' "$config"; then
      if awk -v path="$installed" -v legacy="$legacy_installed" '$1 == "pinentry-program" && ($2 == path || $2 == legacy) { found = 1 } END { exit !found }' "$config"; then
        backup="${config}.pfw-backup.$(date -u +%Y%m%d%H%M%S)"
        cp -- "$config" "$backup"
        temporary="$(mktemp "${homedir}/.pfw-gpg-agent.XXXXXX")"
        awk -v path="$installed" -v legacy="$legacy_installed" '$1 != "pinentry-program" || ($2 != path && $2 != legacy) {print}' "$config" > "$temporary"
        chmod 600 "$temporary"
        mv -- "$temporary" "$config"
        gpgconf --kill gpg-agent || true
      fi
    fi
  fi

  if "$revoked_on_windows"; then
    if [[ -x "$installed" ]]; then
      "$installed" identity remove "$config_dir"
    elif [[ -x "$legacy_installed" ]]; then
      "$legacy_installed" identity remove "$config_dir"
    else
      rm -f -- "${config_dir}/client.pfx" "${config_dir}/client.cer" "${config_dir}/broker.cer"
      rmdir -- "$config_dir" 2> /dev/null || true
    fi
    printf 'Local pfw identity removed after confirmed Windows removal.\n'
  elif [[ -f "${config_dir}/client.pfx" || -f "${config_dir}/client.cer" ]]; then
    printf 'Remove the pairing of this public client certificate on Windows before removing the Linux identity:\n'
    printf '  %s\n' "${config_dir}/client.cer"
    printf 'On Windows: pfw.exe client remove <Windows path to client.cer>\n'
    printf 'Then rerun: curl -fsSL %s | bash -s -- --uninstall --revoked-on-windows\n' "$setup_url"
  fi

  if [[ -f "$installed" ]]; then rm -- "$installed"; fi
  if [[ -f "$legacy_installed" ]]; then rm -- "$legacy_installed"; fi
  printf 'pfw binary removed.\n'
  exit 0
fi

for executable in curl sha256sum gpgconf; do
  command -v "$executable" > /dev/null 2>&1 || {
    printf 'Required command not found: %s\n' "$executable" >&2
    exit 1
  }
done

temporary="$(mktemp -d)"
trap 'rm -rf -- "$temporary"' EXIT
base="https://github.com/${repo}/releases/latest/download"
curl --fail --location --retry 3 --silent --show-error "${base}/${asset}" --output "${temporary}/${asset}"
curl --fail --location --retry 3 --silent --show-error "${base}/SHA256SUMS.txt" --output "${temporary}/SHA256SUMS.txt"
expected="$(awk -v name="$asset" '$2 == name { print $1 }' "${temporary}/SHA256SUMS.txt")"
actual="$(sha256sum "${temporary}/${asset}" | cut -d ' ' -f 1)"
if [[ -z "$expected" || "$expected" != "$actual" ]]; then
  printf 'Release checksum verification failed.\n' >&2
  exit 1
fi

install -d -m 700 "$config_dir"
install -d -m 700 "$bin_dir"
install -m 755 "${temporary}/${asset}" "$installed"
if [[ ! -f "${config_dir}/client.pfx" ]]; then
  "$installed" identity init "$config_dir"
elif "$renew"; then
  "$installed" identity renew "$config_dir"
  printf 'pfw certificate renewed. Pair it again on Windows with -ReplacePairing before the next use.\n'
fi

if [[ -n "$broker_certificate" ]]; then
  if "$replace_broker"; then
    "$installed" identity trust-broker "$broker_certificate" --replace --dir "$config_dir"
  else
    "$installed" identity trust-broker "$broker_certificate" --dir "$config_dir"
  fi
fi

printf 'pfw installed at: %s\n' "$installed"
printf 'Windows bridge setup: https://exec.baliestri.dev/pfw-setup-bridge.ps1\n'
printf 'Give it this public certificate: %s\n' "${config_dir}/client.cer"
if [[ ! -f "${config_dir}/broker.cer" ]]; then
  printf 'Broker public certificate is not pinned yet; supply --broker-certificate before activation.\n'
fi

if ! "$activate"; then
  printf 'After Windows pairing, rerun with your broker certificate path:\n'
  printf '  curl -fsSL %s | bash -s -- --broker-certificate /mnt/c/path/to/broker.cer --activate\n' "$setup_url"
  exit 0
fi

[[ -f "${config_dir}/broker.cer" ]] || {
  printf 'Broker identity must be pinned before activating pfw.\n' >&2
  exit 1
}

homedir="$(gpgconf --list-dirs homedir)"
install -d -m 700 "$homedir"
config="${homedir}/gpg-agent.conf"
if [[ -f "$config" ]] && grep -Eq '^[[:space:]]*pinentry-program[[:space:]]' "$config"; then
  if awk -v path="$installed" -v legacy="$legacy_installed" '$1 == "pinentry-program" && $2 != path && $2 != legacy { different = 1 } END { exit !different }' "$config" && ! "$replace"; then
    printf 'Existing pinentry-program found; use --replace after reviewing gpg-agent.conf.\n' >&2
    exit 1
  fi

  cp -- "$config" "${config}.pfw-backup.$(date -u +%Y%m%d%H%M%S)"
fi

temporary_config="$(mktemp "${homedir}/.pfw-gpg-agent.XXXXXX")"
if [[ -f "$config" ]]; then
  awk '$1 != "pinentry-program" {print}' "$config" > "$temporary_config"
fi
printf 'pinentry-program %s\n' "$installed" >> "$temporary_config"
chmod 600 "$temporary_config"
mv -- "$temporary_config" "$config"
gpgconf --kill gpg-agent
if [[ -f "$legacy_installed" ]]; then rm -- "$legacy_installed"; fi
printf 'WSL gpg-agent now uses pfw as its pinentry.\n'
