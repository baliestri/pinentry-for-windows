# Pinentry for Windows

Use the familiar **Windows Security** window to enter GnuPG passphrases on Windows or in WSL2. An optional, per-key
cache uses **Windows Hello** before returning a saved passphrase. Your private keys and `gpg-agent` stay where they are;
the WSL relay forwards only the pinentry conversation to the Windows desktop.

## What it looks like

| Signing request from Windows                                                                                                               | Signing request from WSL2 (`archlinux`)                                                                                                           |
|:-------------------------------------------------------------------------------------------------------------------------------------------|:--------------------------------------------------------------------------------------------------------------------------------------------------|
| <img src=".github/images/windows-security-windows.png" alt="Windows Security passphrase prompt for a Windows signing request" width="420"> | <img src=".github/images/windows-security-wsl.png" alt="Windows Security passphrase prompt labeled Pinentry for Windows [archlinux]" width="420"> |

Both are real Windows Security windows opened with **fictitious signing requests** for these screenshots. The WSL title
shows the paired distribution; there is no editable username field. You never need to launch a Windows `.exe` from WSL.

## Requirements

- Windows 11 24H2 or newer, signed in to an interactive desktop session.
- GnuPG on Windows, WSL2, or both, depending on where your keys live.
- PowerShell 7 (`pwsh`) for the Windows installer and broker setup commands shown below. The WSL installer needs Bash,
  `curl`, `sha256sum`, and `gpgconf`.
- For WSL2: a running distribution and permission to register the broker's Hyper-V service **once** in an elevated
  Windows Command Prompt. Normal prompts do not need elevation.
- For optional persistent cache: Windows Hello with a platform WebAuthn credential that supports PRF. Passphrase entry
  still works when this is unavailable.
- For a source build only: the .NET 10 SDK. Release executables are Native AOT.

## Choose where your key lives

| Your GnuPG key is in | Configure this `pinentry-program`                                 | The prompt appears on                              |
|:---------------------|:------------------------------------------------------------------|:---------------------------------------------------|
| Windows              | `pfw.exe`, `pfw-windows-x86_64.exe`, or `pfw-windows-aarch64.exe` | Windows desktop                                    |
| WSL2                 | `pfw`, `pfw-linux-x86_64`, or `pfw-linux-aarch64`                 | Windows desktop, labeled with the WSL distribution |

For WSL2, install the Windows side first, then [pair the distribution](#add-a-wsl2-distribution). Pair each distribution
separately; Windows and WSL private keys are never copied between them.

## Install on Windows

### With Scoop

Install directly from this repository's built-in Scoop bucket (no elevation required):

```powershell
scoop bucket add pinentry-for-windows https://github.com/baliestri/pinentry-for-windows
scoop install pinentry-for-windows/pinentry-for-windows
```

Scoop installs `pfw.exe` for your architecture (`64bit` / `x86_64` or `arm64` / `aarch64`) and adds a `pfw` shim to
`PATH`. It does **not**
modify `gpg-agent.conf` automatically. To configure Windows GnuPG interactively (backing up `gpg-agent.conf`, asking
before replacing an existing `pinentry-program`, and restarting `gpg-agent`), run `pfw configure`, then verify
prerequisites with `pfw doctor`:

```powershell
pfw configure
pfw doctor
```

Pass `--print-only` to `pfw configure` to print the exact `pinentry-program` line without modifying any file, or
`--no-restart-agent` to skip restarting `gpg-agent`. Update later with `scoop update pinentry-for-windows`.

### With `ubi`

If you use [`ubi`](https://github.com/houseabsolute/ubi) (Universal Binary Installer):

```powershell
ubi --project baliestri/pinentry-for-windows --exe pfw --in "$HOME\bin"
pfw configure
pfw doctor
```

### With the setup script

Run from any directory in PowerShell 7:

```powershell
irm 'https://exec.baliestri.dev/pfw-setup.ps1' | iex
```

The shortcut URLs currently return HTTP 302 to the raw scripts on `develop`; the commands stay the same when the
shortcuts later point to `main`. `irm` follows that redirect automatically.

The installer chooses `pfw-windows-x86_64.exe` or `pfw-windows-aarch64.exe`, verifies its release SHA-256 checksum,
configures the **Windows**
`gpg-agent.conf`, and restarts the Windows agent. If it finds another `pinentry-program`, it asks before replacing it.
The default installation directory is GnuPG's `bindir`, which may require running the installation shell with elevation;
the installed pinentry itself runs normally as your Windows user.

To check prerequisites without opening a prompt or creating a Windows Hello credential, run the installed binary:

```powershell
& 'C:\path\to\pfw-windows-x86_64.exe' doctor
```

Use the actual installed path and architecture. Once configured, signing with an existing Windows GnuPG key brings up
the **Pinentry for Windows** window. To pass `-Update`, `-NoRestartAgent`, or `-InstallDirectory <path>` to a streamed
script, invoke the fetched text as a scriptblock instead of `iex`:

```powershell
& ([scriptblock]::Create((irm 'https://exec.baliestri.dev/pfw-setup.ps1'))) -Update
```

<details>
<summary>Manual Windows configuration</summary>

Set this line in the Windows GnuPG home directory's `gpg-agent.conf`, then run `gpgconf --kill gpg-agent`:

```text
pinentry-program C:/path/to/pfw-windows-x86_64.exe
```

</details>

### Other package managers

Distribution via **WinGet** and **Chocolatey** is under consideration, but because of how those package managers handle
installation and per-user configuration, it remains undecided. For now, use Scoop or the setup script above.

## Add a WSL2 distribution

Do this only if your **private key lives in WSL2**. The Windows executable and the Linux `pfw`, which relays the prompt,
must trust each other's public certificates; the relay never receives the broker's private key. Both programs are
called `pfw`; the commands below say which side each one runs on.

### With the built-in CLI (recommended when `pfw` is already installed on both sides)

1. **Initialize the Windows broker** as your normal Windows user (also prints the one-time elevated `reg add` command if
   the Hyper-V service is not registered yet, and can enable sign-in autostart and start the broker):

   ```powershell
   pfw configure --bridge
   ```

   Note the printed path to the public `broker.cer`. Run **only the printed `reg add` command** once in an elevated
   Command Prompt.

2. **Install and initialize `pfw` in the WSL distribution** that owns your GnuPG key. You can install it
   with **Nix** (built from source via this repository's flake), with **`ubi`** (downloads the prebuilt Native AOT
   binary from GitHub Releases), or from a source build:

   ```bash
   # With Nix (flakes enabled)
   nix profile install github:baliestri/pinentry-for-windows

   # Or with ubi (Universal Binary Installer)
   ubi --project baliestri/pinentry-for-windows --exe pfw --in ~/.local/bin
   ```

   Then initialize the Linux-only relay identity under `~/.config/PinentryForWindows/relay` (`0700` dir, `0600` key) and
   note the printed path to the public `client.cer`:

   ```bash
   pfw configure
   ```

3. **Approve the WSL client on Windows.** Replace `archlinux` and `YOUR_USER` with your actual values; the distribution
   name becomes the label on the Windows Security window:

   ```powershell
   pfw client approve '\\wsl.localhost\archlinux\home\YOUR_USER\.config\PinentryForWindows\relay\client.cer' wsl:archlinux
   ```

4. **Start the broker on Windows** (if you did not start it in step 1) and **pin `broker.cer` + activate pinentry in
   WSL**:

   ```powershell
   pfw broker start
   ```

   ```bash
   pfw configure --broker-cert /mnt/c/path/to/broker.cer --activate-pinentry
   ```

   Verify both sides anytime with `pfw doctor`, on Windows and in WSL. On Windows, `pfw client list` shows each paired
   distribution with its certificate fingerprint and expiry date.

### With the setup scripts (downloads releases automatically)

1. **Set up the Windows broker** as your normal Windows user, after installing the executable:

   ```powershell
   irm 'https://exec.baliestri.dev/pfw-setup-bridge.ps1' | iex
   ```

   The script finds the executable for your architecture in GnuPG's `bindir`, decoding paths such as `C%3a\Users\...`.
   If you installed via Scoop or elsewhere, invoke the fetched script as a scriptblock with `-ExecutablePath` (for
   Scoop, `-ExecutablePath "$(scoop prefix pinentry-for-windows)\pfw.exe"`).
   The script prints the location of public `broker.cer`, a command to start the broker **now**, and a one-time
   `reg add` command. Run **only that printed registration command** in an elevated Command Prompt. The setup script
   does not elevate itself. It also configures broker startup at your next Windows sign-in.

2. **Prepare the relay in the WSL distribution** that owns your GnuPG key:

   ```bash
   curl -fsSL https://exec.baliestri.dev/pfw-setup-wsl.sh | bash
   ```

   `wget -qO- https://exec.baliestri.dev/pfw-setup-wsl.sh | bash` is equivalent. Both follow the redirect; the
   installed script still needs `curl` to download the release. This first call prepares the Linux identity but does
   not activate `gpg-agent` until the Windows broker has approved it.

3. **Approve the WSL client on Windows:**

   ```powershell
   & ([scriptblock]::Create((irm 'https://exec.baliestri.dev/pfw-setup-bridge.ps1'))) `
     -Distribution archlinux `
     -RelayCertificatePath '\\wsl.localhost\archlinux\home\YOUR_USER\.config\PinentryForWindows\relay\client.cer'
   ```

   For a nondefault Windows installation, also pass `-ExecutablePath` here.

4. **Start the broker for this session** (`pfw broker start`, or sign out and back in to use autostart), then activate
   the relay in WSL:

   ```bash
   curl -fsSL https://exec.baliestri.dev/pfw-setup-wsl.sh | \
     bash -s -- --broker-certificate /mnt/c/path/to/broker.cer --activate
   ```

   Substitute the mounted path of the `broker.cer` printed in step 1. `wget -qO-` can replace `curl -fsSL` here as well.
   If WSL's `gpg-agent.conf` already has another pinentry, inspect it first; pass `--replace` only if you want to change
   it. The script backs up the file before updating it. Signing with an existing **WSL** key now shows **Pinentry for
   Windows [archlinux]** on the Windows desktop.

Repeat steps 2–4 for each additional distribution. Its client certificate, display label, and cached entries remain
separate. WSL1 and noninteractive/headless Windows sessions are not supported.

To remove a pairing on Windows, run `pfw client remove wsl:archlinux`. It asks for confirmation; pass `--yes` in a
script. A client can also be named by its `client.cer` path or by the first 8 or more digits of its fingerprint, as
shown by `pfw client list`. `pfw doctor` warns about pairings of distributions that are no longer installed.

<details>
<summary>Renew the bridge certificates (they are valid for one year)</summary>

The broker and each relay hold a self-signed certificate that expires one year after it was created. `pfw doctor`, on
Windows and in WSL, lists the expiry dates and warns 30 days ahead; an expired certificate stops the bridge with an
explicit message. Each side renews on its own and keeps the other side's pairing.

**Relay certificate** (per distribution). Renew it in WSL, then replace the pairing on Windows:

```bash
pfw identity renew
```

```powershell
pfw client replace '\\wsl.localhost\archlinux\home\YOUR_USER\.config\PinentryForWindows\relay\client.cer' wsl:archlinux
```

Cached passphrases are bound to the client certificate, so entries saved from that distribution must be saved again.

**Broker certificate.** Renew it on Windows, restart the broker, then pin the new certificate in every paired
distribution:

```powershell
pfw broker renew
pfw broker stop
pfw broker start
```

```bash
pfw identity trust-broker /mnt/c/path/to/broker.cer --replace
```

</details>

<details>
<summary>Manual WSL configuration and file permissions</summary>

After pairing, add `pinentry-program /home/YOUR_USER/.local/bin/pfw` (or `pfw-linux-x86_64`) to that
distribution's `gpg-agent.conf` and run `gpgconf --kill gpg-agent`. Keep the relay identity on the Linux filesystem,
with `0700` on its directory and `0600` on its private key. A Windows-mounted drive may report broader permissions even
after `chmod`, so the relay refuses to use a key stored there.

</details>

<details>
<summary>Coming from 2.x</summary>

The Linux binary is now `pfw` (release assets `pfw-linux-<arch>`) instead of `pfw-relay`. In WSL, `pfw doctor` warns
when `gpg-agent.conf` still points at `pfw-relay` or `pfw-relay-linux-<arch>`; `pfw doctor --fix` or
`pfw configure --activate-pinentry` points that line at `pfw`. The relay identity stays in
`~/.config/PinentryForWindows/relay`, so existing pairings keep working.

On Windows, the broker accepts the 2.x forwarding options (`--enable-gpg-agent`, `--enable-ssh-agent`,
`--gpg-extra-socket`, `--ssh-agent-pipe`) but ignores them with a notice, and `pfw doctor --fix` rewrites a sign-in
autostart entry that still carries them. `pfw client revoke <cert>` from 2.x is now `pfw client remove <client>`;
`client revoke` takes a protocol away from a client instead. The 2.x `gpg-agent` and SSH approvals of each client are
kept as grants of the matching protocols, which `pfw client list` shows.

</details>

## Windows-hosted GnuPG and SSH keys

Using a GnuPG key held by the Windows `gpg-agent` (such as a YubiKey connected to Windows), or SSH keys served on
Windows, from WSL2 or a Dev Container is not part of `pfw`. That forwarding is moving to the optional `tunnel` module,
which has not been published yet. When it is, it will install with `pfw module install tunnel` on both sides; see
[modules](wiki/modules.md). Until then, stay on 2.3.x if you rely on it; the
[`S.gpg-agent.extra` guide](wiki/wsl-windows-gpg-agent.md) and the [SSH agent guide](wiki/wsl-windows-ssh-agent.md)
describe the 2.3.x behavior. After an upgrade, `pfw doctor` in WSL warns when the 2.x agent relay service
(`pfw-agent-relay.service`) is still installed.

## Sign and use the optional cache

Sign as usual with GnuPG. If it needs a passphrase, enter it in Windows Security; the window title identifies whether
the request came from Windows or from a paired WSL distribution. Your GnuPG private key stays in its original keyring.

For a **software key**, Windows Security may show **Remember me**. It appears only when `gpg-agent` allows external
caching and supplies a stable key identity. Check it if you want this passphrase saved; Windows Hello protects the
initial device credential and asks for a fresh verification whenever the persistent cache is read. The two windows
below are from that **first-time setup** (later reads also require Hello):

| Create the protected credential                                                                                                                        | Confirm with Windows Hello                                                                                                                                 |
|:-------------------------------------------------------------------------------------------------------------------------------------------------------|:-----------------------------------------------------------------------------------------------------------------------------------------------------------|
| <img src=".github/images/windows-hello-setup.png" alt="Windows Security offering to save the Pinentry for Windows passkey on this device" width="400"> | <img src=".github/images/windows-hello.png" alt="Windows Hello asking for a PIN while creating the protected Pinentry for Windows credential" width="400"> |

If Hello is cancelled or unavailable, enter the passphrase in Windows Security instead. **Smart-card and hardware-token
PINs are never offered this persistent cache**; the card, `gpg-agent`, and `scdaemon` manage those PINs. Also note that
`gpg-agent` can temporarily reuse a passphrase from its **own** in-memory cache, so a repeat signature may show no
pinentry window at all.

To remove the optional persistent cache credential and all its entries, run:

```powershell
& 'C:\path\to\pfw-windows-x86_64.exe' cache clear
```

## Troubleshooting

Every error carries a code such as `PFW201`, with its cause and fix. Look it up in the
[error code reference](wiki/errors.md), which also translates messages from older releases.

| What you see                          | What to check                                                                                                                                                                                                         |
|:--------------------------------------|:----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| No prompt on Windows                  | Run `pfw doctor` (or `pfw doctor --fix`) using your installed path, check the Windows `gpg-agent.conf`, then restart that agent with `gpgconf --kill gpg-agent`.                                                      |
| No WSL prompt                         | Start the broker (`pfw broker start`), confirm the one-time Hyper-V service registration and WSL certificate pairing, and activate the relay in that distribution. Restart its agent with `gpgconf --kill gpg-agent`. |
| Relay refuses its private key         | Keep `~/.config/PinentryForWindows/relay` on the **Linux** filesystem, not under `/mnt/c`; its directory needs `0700` and its private key `0600` (`pfw doctor --fix` in WSL can repair permissions).                  |
| No **Remember me** box                | Card PINs and requests without external-cache permission or a stable software-key identity are not eligible. Normal passphrase entry still works.                                                                     |
| Hello cancelled or not available      | Type the passphrase normally. `pfw doctor` reports prerequisites but does not prove that a PRF assertion succeeds on this device.                                                                                     |
| Second signature shows no window      | `gpg-agent` may already have the passphrase in its own short-lived cache; it did not necessarily access the persistent cache.                                                                                         |
| Bridge reports an expired certificate | Bridge certificates last one year. Follow [Renew the bridge certificates](#add-a-wsl2-distribution); `pfw doctor` shows the dates.                                                                                    |
| **Remember me** no longer saves       | The Windows Hello passkey was probably removed. Run `pfw cache clear` to drop the unusable entries; the next saved passphrase creates a new passkey.                                                                  |

Set `PFW_VERBOSE=1` before starting the affected pinentry, broker, or relay for fixed-category diagnostics on stderr.
Windows and WSL each read their **own** environment; restart the corresponding `gpg-agent` after changing it. Extra
events never include passphrases, key descriptions, grips, or certificates.

## Uninstall

If you installed with Scoop, remove or restore your `gpg-agent.conf` entry (and optionally clear the persistent cache
and broker material) before uninstalling the package:

```powershell
pfw configure --undo
scoop uninstall pinentry-for-windows
```

If you installed with the setup script, pass `-Uninstall` to the streamed script:

```powershell
& ([scriptblock]::Create((irm 'https://exec.baliestri.dev/pfw-setup.ps1'))) -Uninstall
```

The setup script removes only its own GnuPG setting, clears the persistent cache and associated broker material, and
removes its own HKCU startup entry before deleting the binary. Use `-DataDirectory` or `-BrokerDirectory` if you changed
their defaults. Neither uninstall path removes the HKLM Hyper-V service registration or stops a broker already running;
remove the registration with elevation when no installation uses it.

For WSL, first remove the `pinentry-program` setting while preserving the public `client.cer`:

```bash
pfw configure --undo
```

Remove the pairing on Windows with `pfw client remove wsl:<distro>`, then remove the Linux identity:

```bash
pfw configure --undo --revoked-on-windows
```

(If you installed the relay with `setup-wsl.sh`, you can also use
`curl -fsSL https://exec.baliestri.dev/pfw-setup-wsl.sh | bash -s -- --uninstall` and `--uninstall --revoked-on-windows`
to delete the downloaded binary as well.) Use the confirmation flag only after revocation (or after the Windows broker
identity has itself been removed).

## Technical reference

<details>
<summary>Command-line interface, cache details, and Assuan protocol</summary>

### How the bridge works

The Windows executable serves the local `gpg-agent` over binary stdin/stdout. In WSL2, a Linux relay sends the same
Assuan bytes over `AF_VSOCK` to a Windows broker on `AF_HYPERV`. TLS 1.3 authenticates both sides using separately
paired
certificates; an unpaired client is rejected before the Assuan greeting. The broker follows the current WSL VM ID after
a restart, while the paired certificate (not that VM ID) identifies the distribution. It notices a restart by watching
the VM's host process and only runs `wsl.exe` when that process appears or changes, so an idle broker neither spawns
processes nor keeps a distribution awake. There is no implicit TCP fallback.
The relay writes only Assuan to stdout; redacted errors and opt-in diagnostics go to stderr.

### Command-line interface

The Windows binary accepts these commands (paths are local to Windows):

| Invocation                                              | Purpose                                                                                           |
|---------------------------------------------------------|---------------------------------------------------------------------------------------------------|
| `pfw.exe`                                               | Serve one local Assuan pinentry session on stdin/stdout.                                          |
| `pfw.exe --help` or `-h`                                | Show product title (`Pinentry for Windows`), version, license, and command usage.                 |
| `pfw.exe --version` or `-V`                             | Print product title, `vX.Y.Z`, commit SHA/date, and license (`zlib/libpng License`).              |
| `pfw.exe ... --no-color`                                | Disable ANSI/colored output for any command (also honors `NO_COLOR`).                             |
| `pfw.exe doctor [--fix] [--yes]`                        | Check prerequisites, GnuPG, cache, and WSL2 bridge (optionally fix issues).                       |
| `pfw.exe configure [--gpg \| --bridge \| --undo] [...]` | Guided setup or teardown for Windows GnuPG and optional WSL2 bridge (`--print-only` supported).   |
| `pfw.exe cache clear [<key\|dir>]`                      | Clear persistent cache (all, local 40-hex keygrip with optional `n/`/`s/`/`u/`, or explicit dir). |
| `pfw.exe broker init\|renew\|reset [<dir>]`             | Create, renew, or remove Windows broker identity and paired clients.                              |
| `pfw.exe broker run\|start [<dir>]`                     | Run the Windows broker in the foreground, or start it hidden in the background.                   |
| `pfw.exe broker stop\|status [<dir>]`                   | Stop or inspect the background Windows broker (`0` running, `1` stopped).                         |
| `pfw.exe broker autostart enable [<dir>]` / `disable`   | Manage HKCU sign-in autostart for the background Windows broker.                                  |
| `pfw.exe broker vm-id <distribution>`                   | Report the running WSL VM ID, or `not running`.                                                   |
| `pfw.exe client list`                                   | List paired clients with origin, fingerprint prefix, expiry date, and granted protocols.          |
| `pfw.exe client approve\|replace <cert> wsl:<distro>`   | Pair a public WSL client certificate, or pair a renewed one and remove that origin's old pairing. |
| `pfw.exe client remove <client> [--yes]`                | Remove a pairing and its grants, after confirmation.                                              |
| `pfw.exe client grant\|revoke <client> <protocol>`      | Record or remove a module protocol, such as `pfw-ssh-agent/1`, for a client.                      |
| `pfw.exe module list\|install\|update\|remove [...]`    | Manage optional [modules](wiki/modules.md).                                                       |
| `pfw.exe <module> [...]`                                | Run an installed module.                                                                          |

Every `client` command also accepts `--broker-dir <dir>`. `<client>` is a `client.cer` path, an exact origin such as
`wsl:archlinux`, or at least 8 hexadecimal digits from the start of the certificate fingerprint. Removing a client
leaves its cached passphrases encrypted and unusable; `cache clear` deletes every cached entry. No published module
uses grants yet. `--ui-helper` is an internal, per-prompt process mode; it is not a user command.

The Linux binary accepts:

| Invocation                                             | Purpose                                                                    |
|--------------------------------------------------------|----------------------------------------------------------------------------|
| `pfw`                                                  | Serve the WSL pinentry using `~/.config/PinentryForWindows/relay`.         |
| `pfw --run <relay-directory>`                          | Serve Assuan pinentry using an explicit relay identity directory.          |
| `pfw --help` or `-h`                                   | Show product title, version, license, and command usage.                   |
| `pfw --version` or `-V`                                | Print product title, `vX.Y.Z`, commit SHA/date, and `zlib/libpng License`. |
| `pfw ... --no-color`                                   | Disable ANSI/colored output for any command (also honors `NO_COLOR`).      |
| `pfw doctor [--fix] [--yes] [--dir <dir>]`             | Check identity, permissions, certificates, GnuPG, and 2.x leftovers.       |
| `pfw configure [--dir <dir>] [--undo] [...]`           | Guided setup or teardown for the WSL2 pinentry.                            |
| `pfw identity init\|renew\|remove [<relay-directory>]` | Create, renew, or remove the Linux client key and public `client.cer`.     |
| `pfw identity trust-broker <broker.cer> [--replace]`   | Pin or replace the Windows broker's public certificate (`--dir <dir>`).    |
| `pfw module list\|install\|update\|remove [...]`       | Manage optional [modules](wiki/modules.md).                                |
| `pfw <module> [...]`                                   | Run an installed module.                                                   |

For opt-in diagnostics, set `PFW_VERBOSE=1` **before starting** the Windows pinentry/broker or the WSL relay. Each side
reads its own environment; setting the variable in Windows does not turn it on inside WSL. If `gpg-agent` was already
running, restart that environment's agent so its next pinentry child inherits the variable. Extra events go only to
stderr and contain fixed lifecycle/cache categories, never Assuan payloads, passphrases, key descriptions, grips, or
certificate contents. With the variable unset (or any value other than `1`), these extra events are disabled; normal
[coded errors](wiki/errors.md) still appear on stderr.

```powershell
$env:PFW_VERBOSE = '1' # Windows shell starting pfw.exe or its broker
```

```bash
export PFW_VERBOSE=1 # WSL shell starting pfw or its gpg-agent
```

### Cache details and hardware tokens

Persistent cache is opt-in **per passphrase**. `gpg-agent` must send `OPTION allow-external-password-cache`, a stable
software-key identity must be available, and the user must check the save box in Windows Security. Each later cache hit
requests a fresh Windows Hello verification. A protected platform WebAuthn credential releases a PRF-derived encryption
key; entries are authenticated and encrypted with AES-GCM, partitioned by Windows/paired-WSL origin and key identity.
`S PASSWORD_FROM_CACHE` is sent only after a successful Hello-protected retrieval.

If Hello is canceled, unavailable, or fails to return a usable PRF, the user enters the passphrase normally. There is
no silent fallback to an independently decryptable DPAPI cache. `SETERROR` bypasses cache for the next attempt, and
when it follows a passphrase this session served from the cache, that stale entry is removed; an error after typed
input leaves the entry alone. `CLEARPASSPHRASE` removes the matching origin's entry. Old `pfwv2:` PasswordVault
entries are not imported.

**Smart cards and hardware tokens never use this cache.** `SETKEYINFO --clear` and card/token prompts disable read and
write, even when external caching is otherwise allowed. Their PIN handling remains with the token, `gpg-agent`, and
`scdaemon`. `SETKEYINFO --clear`, which `gpg-agent` sends for card PINs, is the control that matters; the additional
check on the prompt text only recognizes English card wording and is a secondary safeguard.

If the Windows Hello passkey is deleted from Windows settings, existing entries can no longer be decrypted and new
ones cannot be saved until `cache clear` removes them. The command clears the local files even when the passkey is
already gone and says so when it could not delete the passkey itself.

Use `doctor` for diagnostics (interactive in a TTY, plain text when piped). It reports Windows Hello
platform-authenticator prerequisites, but does not enroll a credential or claim that PRF has been proven without an
actual assertion. To revoke the local cache credential and remove all entries, run `cache clear` without arguments; the
default data directory is `%LOCALAPPDATA%\PinentryForWindows`. The directory form is useful for a separate test
installation:

```powershell
& 'C:\path\to\pfw-windows-x86_64.exe' doctor
& 'C:\path\to\pfw-windows-x86_64.exe' cache clear
& 'C:\path\to\pfw-windows-x86_64.exe' cache clear "$env:LOCALAPPDATA\PinentryForWindows"
```

`cache clear <40-hex-keygrip>` (also accepting `n/`, `s/`, or `u/` prefixes) removes only the matching **local
Windows** key entry. It does not clear a paired WSL origin; use `CLEARPASSPHRASE` within that origin or clear all
entries explicitly.

Buffers owned by this application are bounded and wiped after use. Windows credential-provider memory, OS transports,
runtime copies, swap, and crash dumps cannot all be erased by the application.

The cache does not defend against software already running as the same Windows user. Such a process can read the
encrypted entries and ask Windows Hello for the same credential, and that prompt looks identical to a legitimate one.
Hello verification is the only barrier: approve a prompt only when you have just started a GnuPG operation, and
reject any verification you did not expect.

### Pinentry protocol behavior

| Assuan command                                 | Behavior                                                                                                                                                     |
|------------------------------------------------|--------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `GETPIN`                                       | Show Windows Security and return the passphrase, or a cancellation/timeout error.                                                                            |
| `CONFIRM` / `CONFIRM --one-button` / `MESSAGE` | Show a native confirmation or information dialog.                                                                                                            |
| `GETINFO version\|pid\|flavor\|ttyinfo`        | Return executable/protocol metadata.                                                                                                                         |
| `SETTITLE`, `SETDESC`, `SETPROMPT`, `SETERROR` | Set per-session dialog text; the Windows Security title for `GETPIN` is fixed as described above, while `SETTITLE` still applies to `CONFIRM` and `MESSAGE`. |
| `SETREPEAT`, `SETREPEATERROR`, `SETTIMEOUT`    | Configure repeat entry and timeout; the repeat-error text is accepted and ignored.                                                                           |
| `SETOK`, `SETCANCEL`, `SETNOTOK`               | Set the button labels of the dialogs; the third label (`SETNOTOK`) is accepted and ignored.                                                                  |
| `SETKEYINFO`, `CLEARPASSPHRASE <keygrip>`      | Set/clear software-key cache identity or remove this origin's cached passphrase.                                                                             |
| `OPTION`, `RESET`, `BYE`, `NOP`, `HELP`        | Handled by AssuanLibrary; `RESET` clears transient state without changing the authenticated origin.                                                          |

Recognized `OPTION` values are `allow-external-password-cache`, `default-ok`, `default-cancel`, `default-notok`, and
`default-prompt`. `grab`, `no-grab`, and unknown options are accepted without changing the Windows credential window.
The relay forwards Assuan bytes without interpreting them; diagnostics never enter protocol stdout.
Local Windows sessions decode dialog text as UTF-8 first, then fall back to the active Windows ANSI code page for
localized GnuPG labels. This supports agents that mix UTF-8 key descriptions with native-encoded prompts. WSL broker
sessions keep UTF-8 decoding, and key identifiers never use the text fallback.

`SETKEYINFO --clear` disables cache eligibility for the current card/token request. A key with a stable 40-hex-digit
grip, optionally prefixed by `n/`, `s/`, or `u/`, may be eligible for software-key caching. `SETERROR` suppresses one
cache read so a rejected passphrase is not immediately reused, and removes the entry it was read from. A passphrase
too long for the secret limit returns a "too large" error instead of a partial value. Successful repeat-passphrase input
sends
`S PIN_REPEATED`; a successful Hello-protected cache read sends `S PASSWORD_FROM_CACHE`. Responses use Assuan's bounded
binary-safe data escaping, and cancellation, timeout, and repeat mismatch return protocol errors rather than a partial
password.

</details>

## Verify a release

Releases published after the provenance workflow change carry a build provenance attestation for each binary, in
addition to `SHA256SUMS.txt`. Verify a downloaded file with the GitHub CLI; earlier releases have no attestation:

```bash
gh attestation verify pfw-windows-x86_64.exe --repo baliestri/pinentry-for-windows
```

The release workflow also Authenticode-signs the two Windows executables. Releases published before that change are
unsigned, and the Linux binaries are never signed this way. Check the signature in PowerShell:

```powershell
Get-AuthenticodeSignature .\pfw-windows-x86_64.exe | Format-List Status, SignerCertificate, TimeStamperCertificate
```

## Build from source

With the .NET 10 SDK, publish the Windows executable on Windows and the Linux one inside the WSL2 distribution:

```powershell
dotnet publish src/PinentryForWindows.Windows/PinentryForWindows.Windows.csproj -c Release -r win-x64
```

```bash
dotnet publish src/PinentryForWindows.Linux/PinentryForWindows.Linux.csproj -c Release -r linux-x64
```

The outputs are `pfw.exe` and `pfw`. To use a local build, run `pfw configure` on Windows (or use the
[manual Windows configuration](#install-on-windows)); for WSL, follow the
[built-in CLI pairing steps](#add-a-wsl2-distribution) (`pfw configure --bridge` on Windows, `pfw configure` in WSL,
`pfw client approve`, and `pfw identity trust-broker`). The Windows broker still needs the one-time service
registration described above.

Tests, validation scripts, and repository conventions are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Acknowledgments

- [Ookii.VmSockets](https://github.com/SvenGroot/Ookii.VmSockets) by Sven Groot informed the minimal Hyper-V/VSock
  endpoint implementation. The NuGet package is **not** a runtime dependency.
  See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for its MIT notice.
- [AssuanLibrary](https://github.com/baliestri/assuan-library) 2.0.1 supplies the Assuan protocol primitives and
  server-session API.

## License

Pinentry for Windows is licensed under the [zlib/libpng License](LICENSE.md).
