# Error codes

`pfw` on Windows and `pfw` in WSL report every failure on stderr with a stable code:

```
error PFW201: this relay does not trust the Windows broker yet
  why: no broker certificate is pinned in /home/you/.config/PinentryForWindows/relay
  fix: pfw identity trust-broker <path to broker.cer>
  help: https://github.com/baliestri/pinentry-for-windows/blob/main/wiki/errors.md#pfw201
```

Search this page for the code. A code never changes meaning and is never reused. Commands exit with `2` when they were
typed incorrectly and with `1` for any other failure. Releases up to v2.2.1 print the name of an internal exception
instead of a code; [the last section](#messages-from-older-releases) translates the common ones.

Each code has an owner, shown in its `Raised by` line: the core shared by both programs, the Windows program, the Linux
program, or the tunnel module that forwards `gpg-agent` and SSH. A retired code keeps its section so its number is never
reused, but nothing raises it anymore.

| Range                                             | Area                                |
| ------------------------------------------------- | ----------------------------------- |
| [1xx](#1xx-command-line-and-environment)          | Command line and environment        |
| [2xx](#2xx-certificates-and-pairing)              | Certificates and pairing            |
| [3xx](#3xx-connection-between-wsl-and-windows)    | Connection between WSL and Windows  |
| [4xx](#4xx-windows-broker)                        | Windows broker                      |
| [5xx](#5xx-gnupg-gpg-agent-and-ssh-agent)         | GnuPG, `gpg-agent` and SSH agent    |
| [6xx](#6xx-prompt-and-cache)                      | Prompt and cache                    |
| [7xx](#7xx-modules)                               | Modules                             |
| [9xx](#9xx-general)                               | General                             |

## Where to look first

- `pfw doctor`, on Windows and in WSL, checks each side and shows the code of every problem it finds.
- The broker does not tell a refused client why it was refused. The reason is recorded only on Windows, in
  `%LOCALAPPDATA%\PinentryForWindows\broker\broker.log`, and `pfw doctor` shows the most recent entry. The log holds the
  UTC time, the code and its fixed title, never paths, origins, passphrases, key details or certificates. It is limited
  to 256 KiB plus one previous file (`broker.log.1`).
- `gpg` hides what its pinentry prints. Run `pfw doctor` in WSL, or `pfw tunnel run` for the tunnel, to see the
  error in your terminal.

In the commands below, `<client.cer>` is the relay certificate as seen from Windows, usually
`\\wsl.localhost\<distro>\home\<user>\.config\PinentryForWindows\relay\client.cer`, and `<broker.cer>` is the broker
certificate as seen from WSL, usually `/mnt/c/Users/<user>/AppData/Local/PinentryForWindows/broker/broker.cer`.

## 1xx: Command line and environment

### PFW101

**Unknown command.** The command or subcommand does not exist in the installed version.

- List the commands with `pfw --help`.
- Check `--version` if you are following documentation for another release.

Raised by: core

### PFW102

**Invalid or incomplete arguments.** An option is unknown, is missing its value, or cannot be combined with the others.
The message never repeats what you typed, because arguments may be sensitive.

- Run `<command> --help` and compare the arguments.
- Put paths that contain spaces in quotes.

Raised by: core

### PFW103

**Invalid value.** The argument was recognized, but its value has the wrong format. For example, `pfw cache clear`
accepts a 40-digit hexadecimal keygrip (optionally prefixed with `n/`, `s/` or `u/`) or an existing data directory.

- Run `<command> --help` for the accepted format.

Raised by: core

### PFW104

**This build of `pfw` does not run on this system.** The Linux build of `pfw` needs Linux under WSL2.

- Install the Windows build with Scoop or from the release page, or run this one inside a WSL2 distribution.

Raised by: core

### PFW105

**The program could not determine its own path.** It needs the path to configure `gpg-agent` or to start a background
process.

- Run the installed program by its full path instead of through an unusual launcher.

Raised by: core

### PFW106

**OpenSSL was not found in this distribution.** The prebuilt Linux `pfw` uses the distribution's `libssl` for
certificates and TLS. Minimal distributions may not include it. The Nix package carries its own OpenSSL and does not
depend on the distribution's.

- Fedora: `sudo dnf install openssl`
- Debian and Ubuntu: `sudo apt install openssl`
- Arch Linux: `sudo pacman -S openssl`

To confirm, run `pfw identity init` (or `pfw doctor`, if the identity already exists).

Raised by: Linux

## 2xx: Certificates and pairing

The relay and the broker each hold a certificate, and each side must accept the other's. See
[Add a WSL2 distribution](../README.md#add-a-wsl2-distribution) for the complete procedure.

### PFW201

**This relay does not trust the Windows broker yet.** No `broker.cer` is pinned in the relay directory, so the relay
does not connect.

1. In WSL, run `pfw identity trust-broker <broker.cer>`.
2. On Windows, make sure this distribution is paired: `pfw client approve <client.cer> wsl:<distro>`.

To confirm, `pfw doctor` in WSL must show a validity date for the pinned broker certificate.

Raised by: Linux

### PFW202

**The broker is not the one this relay trusts.** The certificate presented by the broker differs from the pinned one.
This is expected after `pfw broker renew` or `pfw broker reset`, or when the broker uses another directory.

- If you made that change, run `pfw identity trust-broker <broker.cer> --replace`.
- If you did not, do not replace the pin. Find out which broker is running with `pfw broker status` first.

Raised by: Linux

### PFW203

**The relay certificate has expired.** Relay certificates are valid for one year.

1. In WSL, run `pfw identity renew`.
2. On Windows, run `pfw client replace <client.cer> wsl:<distro>`.
3. If you use `gpg-agent` forwarding, run `pfw tunnel allow <client> gpg` again.

Raised by: Linux

### PFW204

**The pinned broker certificate has expired.** The copy of `broker.cer` stored in WSL is out of date.

- If the broker was already renewed, only run `pfw identity trust-broker <broker.cer> --replace`.
- Otherwise, follow [PFW205](#pfw205).

Raised by: Linux

### PFW205

**The broker certificate has expired.** The broker refuses to listen, because every relay would reject it.

1. On Windows, run `pfw broker renew`, `pfw broker stop` and `pfw broker start`. If you use `gpg-agent` forwarding, also
   run `pfw tunnel enable gpg`.
2. In each paired distribution, run `pfw identity trust-broker <broker.cer> --replace`.

Raised by: Windows

### PFW206

**This relay has no identity yet.** `client.pfx` was not found in the relay directory.

- Run `pfw configure`, or `pfw identity init` and then pair the printed `client.cer` on Windows.
- If you use another directory, pass the same one to every command.

Raised by: Linux

### PFW207

**This relay already has an identity.** Creating another would break the existing pairing.

- Keep using it. To replace the key, run `pfw identity renew` and then `pfw client replace` on Windows.

Raised by: Linux

### PFW208

**Other users can access the relay private key.** The directory must be `0700` and `client.pfx` must be `0600`.

- Run `pfw doctor --fix`.
- Keep the directory on the Linux filesystem. Drives under `/mnt` may ignore these permissions.

Raised by: Linux

### PFW209

**A certificate could not be read.** The file does not exist, cannot be accessed, or is not a certificate.

- Check the path in the `why` line, including the Windows user name and the distribution name.
- In WSL, use the `/mnt/c/...` form of a Windows path. On Windows, use `\\wsl.localhost\<distro>\...`.
- If `client.pfx` is the damaged file, run `pfw identity renew` and pair the new certificate.

On Linux, releases up to v2.2.1 reported a missing file as `OpenSslCryptographicException`, which looks like a problem
with OpenSSL but is not one.

Raised by: core

### PFW210

**The certificate is outside its validity period.** It has expired, or one of the clocks is wrong.

- Compare the date on Windows with `date` in WSL. If WSL is behind after the computer slept, `wsl --shutdown` restarts
  every distribution and corrects it.
- If the certificate has expired, renew it on the side that owns it: [PFW203](#pfw203) or [PFW205](#pfw205).

Raised by: core

### PFW211

**This relay already trusts a different broker.** A pinned broker is never replaced implicitly.

- If the change is expected, repeat the command with `--replace`.

Raised by: Linux

### PFW212

**This client certificate is already paired.** Nothing else is needed to use the pinentry from that distribution.

- To change its name, run `pfw client remove <client.cer>` and approve it again.

Raised by: Windows

### PFW213

**This client certificate is not paired.** Access to `gpg-agent` or to SSH keys can only be given to a paired client. This also happens
when the relay certificate was renewed and Windows still has the previous one.

- First pairing: `pfw client approve <client.cer> wsl:<distro>`.
- After a renewal: `pfw client replace <client.cer> wsl:<distro>`.

Then run `pfw tunnel allow <client> gpg` or `pfw tunnel allow <client> ssh` again.

Raised by: Windows

### PFW214

**Invalid client origin.** The origin is `wsl:` followed by the distribution name, with 5 to 80 characters in total:
ASCII letters, digits, `-`, `_`, `.` or `:`.

- Use the name shown by `wsl --list`, for example `wsl:archlinux`.

Raised by: Windows

### PFW215

**The broker has no identity yet.**

- Run `pfw configure --bridge`, or `pfw broker init`.
- If you use another directory, pass the same one to every command.

Raised by: Windows

### PFW216

**The broker identity cannot be used.** Its files are incomplete or damaged, or were created by another Windows user.
The private key is protected for the user who created it and cannot be copied to another account.

- Run the command as the Windows user who created the broker.
- Otherwise, run `pfw broker reset` and `pfw broker init`. This removes all pairings: approve each distribution again
  and pin the new `broker.cer` in each one with `--replace`.

Raised by: Windows

### PFW217

**No paired client matches.** No paired client has the origin or fingerprint given to the command.

- List the paired clients with `pfw client list` and use an origin or fingerprint from that list.

Raised by: Windows

### PFW218

**More than one paired client matches.** The origin or fingerprint prefix given to the command selects several
pairings, and the command changes only one.

- Use a longer fingerprint from `pfw client list`.

Raised by: Windows

## 3xx: Connection between WSL and Windows

### PFW301

**The Windows broker did not answer** within 15 seconds.

1. On Windows, run `pfw broker status` and, if it is stopped, `pfw broker start`.
2. Run `pfw doctor` and fix any [PFW401](#pfw401).
3. Check that the name used in `pfw client approve` is the exact name shown by `wsl --list`. The broker uses it to find
   the WSL virtual machine; `pfw broker vm-id <distro>` must print an identifier while the distribution is running.

Raised by: Linux

### PFW302

**This system cannot open a VM socket to Windows.** The distribution runs on WSL1, or its kernel has no `AF_VSOCK`
support. Containers may also block this socket family; see
[the Dev Container guide](tunnel.md#4-use-it-in-a-dev-container).

- Check the version with `wsl --list --verbose` and convert it with `wsl --set-version <distro> 2`.
- Update WSL with `wsl --update`.

Raised by: Linux

### PFW303

**The secure connection could not be established.** The TLS handshake failed or timed out for a reason without a more
specific code.

- Run `pfw doctor` on Windows and in WSL, and fix the certificate problems they show.
- For a [module](modules.md) channel, both sides also report this code when no module installed on Windows serves the
  protocol that WSL asked for. Run `pfw module list` on Windows.

Raised by: core

### PFW304

**The broker refused this connection.** It closed the connection before sending anything. The relay cannot know the
reason, but Windows can: run `pfw doctor` there and look at the last broker error.

| Last broker error   | Meaning                                                  |
| ------------------- | -------------------------------------------------------- |
| [PFW404](#pfw404)   | This distribution is not paired, or its pairing expired  |
| [PFW405](#pfw405)   | It is paired, but has no access to `gpg-agent`           |
| [PFW408](#pfw408)   | It is paired, but cannot use the Windows SSH keys        |
| [PFW406](#pfw406)   | The module for the protocol ended with an error          |
| [PFW409](#pfw409)   | It is paired, but has no grant for the protocol it asked |
| [PFW703](#pfw703)   | The module was removed while the client was connecting   |
| [PFW503](#pfw503)   | The Windows `gpg-agent` is unavailable                   |
| [PFW509](#pfw509)   | The Windows SSH agent is unavailable                     |
| [PFW511](#pfw511)   | The SSH agent pipe belongs to another user               |

Raised by: Linux

### PFW305

**The connection was lost during the session.** The broker stopped, WSL is restarting, or the calling program ended.

- Try again. If it repeats, check `pfw doctor` on Windows.

Raised by: Linux

## 4xx: Windows broker

### PFW401

**The Hyper-V socket service is not registered.** Windows needs a one-time registration, made by an administrator,
before WSL can reach the broker.

- Run `pfw configure --bridge` or `pfw doctor`, and execute the `reg add` command it shows in an elevated Command
  Prompt. Only that command needs elevation; keep running the broker as your normal user.

Raised by: Windows

### PFW402

**The broker could not be started** in the background.

- Run `pfw broker run` to see the error in the terminal.

Raised by: Windows

### PFW403

**The broker could not listen for WSL connections.** Another broker is already listening, or the WSL virtual machine
restarted at that moment.

- Run `pfw broker stop`, close any terminal running `pfw broker run`, and run `pfw broker start`.

Raised by: Windows

### PFW404

**A WSL client was refused: not paired.** This is recorded on Windows; the relay shows [PFW304](#pfw304).

- First pairing: `pfw client approve <client.cer> wsl:<distro>`.
- After `pfw identity renew` in WSL: `pfw client replace <client.cer> wsl:<distro>`.
- If you do not recognize the attempt, do not approve anything. The client received no data.

Raised by: Windows

### PFW405

Retired in 3.0.0: per-client access is now a grant per protocol; see [PFW409](#pfw409). This number is never reused.

**A WSL client was refused: no `gpg-agent` access.** The distribution is paired for pinentry only. Access to the Windows
`gpg-agent` is a separate permission; the relay shows [PFW304](#pfw304).

- In 2.2.0 through 2.3.x, allow it with `pfw client approve-agent <client.cer>`. No restart is needed.
- After `pfw client replace`, this permission must be granted again.

To confirm, `pfw doctor` must show `(gpg-agent-extra)` next to the client. The
[security model](tunnel.md#security-model) says what this permission allows.

Raised by: Windows

### PFW406

**A WSL session ended with an error** after the client had been accepted. For a [module](modules.md) session, the module
could not be started or exited with an error.

- For the tunnel module, run `pfw doctor` on Windows: the section `MODULE TUNNEL` shows a target that is not enabled or
  an agent that does not answer.
- Otherwise, try again. If it repeats, stop the broker and run it in a terminal with `PFW_VERBOSE=1`: `pfw broker run`.

Raised by: Windows

### PFW407

**The broker autostart entry cannot be used.** The `PinentryForWindowsBroker` value under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` is inaccessible, broken, or belongs to another program. `pfw` does
not change an entry it does not recognize.

- If `pfw doctor` says that the entry uses a command from before v2.2.0, run `pfw doctor --fix`. The old
  `--broker` form is no longer accepted, so the broker does not start at sign-in.
- Otherwise, inspect the value in the Registry Editor and delete it if it is left over from an old installation.
- Run `pfw broker autostart enable`.

Raised by: Windows

### PFW408

Retired in 3.0.0: per-client access is now a grant per protocol; see [PFW409](#pfw409). This number is never reused.

**A WSL client was refused: no SSH access.** The distribution is paired, but use of the Windows SSH keys is a separate
permission; the relay shows [PFW304](#pfw304).

- In 2.2.0 through 2.3.x, allow it with `pfw client approve-ssh <client.cer>`. No restart is needed.
- After `pfw client replace`, this permission must be granted again.

The [security model](tunnel.md#security-model) says what this permission allows.

Raised by: Windows

### PFW409

**A WSL client was refused: protocol not granted.** The client is paired and a module installed on Windows serves the
protocol it asked for, but this client has no grant for that protocol. This is recorded on Windows; the client only
sees the connection close.

- Grant it: `pfw client grant <client> <protocol>`, for example `pfw client grant wsl:archlinux pfw-ssh-agent/1`.
- `pfw client list` shows the grants of each client. `pfw client replace` and `pfw client remove` delete them.

Raised by: Windows

## 5xx: GnuPG, gpg-agent and SSH agent

### PFW501

**`gpgconf` was not found.** GnuPG is not installed in this environment, or is not in `PATH`.

- Install GnuPG and open a new terminal. `gpgconf --version` must work.

Raised by: core

### PFW502

**`gpgconf` did not return a usable answer.** It failed, took too long, or did not report the requested path.

- Run `gpgconf --list-dirs` and fix the error it shows, often an invalid line in a GnuPG configuration file.

Raised by: core

### PFW503

**The Windows `gpg-agent` could not be reached** through `S.gpg-agent.extra`.

1. On Windows, run `gpgconf --kill gpg-agent` and `gpgconf --launch gpg-agent`.
2. Check that the file shown by `gpgconf --list-dirs agent-extra-socket` exists.

Raised by: tunnel module

### PFW504

**The `gpg-agent` socket file is invalid.** On Windows, `S.gpg-agent.extra` is a small file with a port and a key. The
file found has another format.

- If you used `pfw tunnel enable gpg --socket`, check that the file is the Windows `S.gpg-agent.extra`.
- Run `gpgconf --kill gpg-agent` and `gpgconf --launch gpg-agent` to create the file again.

Raised by: tunnel module

### PFW505

**The broker is not forwarding `gpg-agent`.** `gpg-agent` forwarding is not enabled in the tunnel module on Windows.

- On Windows, run `pfw tunnel enable gpg`.

Raised by: tunnel module

### PFW506

**The agent socket path cannot be used.** It must be an absolute path on the Linux filesystem, not under `/mnt`.

- Set `XDG_RUNTIME_DIR` to a directory such as `/run/user/1000`, or unset it to use `/tmp`.

Raised by: tunnel module

### PFW507

**The agent socket is already in use.** Another process is listening on that path, usually another tunnel.

- Run `pfw tunnel stop`, or close the other program, then run `pfw tunnel start`.
- If the tunnel was installed as a service, use `systemctl --user stop pfw-tunnel.service`. The service of 2.x is
  `pfw-agent-relay.service`.

Raised by: tunnel module

### PFW508

**The tunnel could not be started in the background.** Its process could not be created, exited right away, or did
not open its sockets.

- Run `pfw tunnel run` to see the error in the terminal.

Raised by: tunnel module

### PFW509

**The Windows SSH agent could not be reached.** Nothing answers on `\\.\pipe\openssh-ssh-agent`, or the agent closed the
connection without a valid answer.

1. On Windows, run `ssh-add -l`. It must list your key.
2. If it cannot connect, follow
   [Prepare the agent on Windows](tunnel.md#1-prepare-the-agent-on-windows). If it worked before, GnuPG
   may have [stopped serving SSH](tunnel.md#limits): restart it.
3. If you used `pfw tunnel enable ssh --pipe`, check the name.

Raised by: tunnel module

### PFW510

**The broker is not forwarding the SSH agent.** SSH agent forwarding is not enabled in the tunnel module on
Windows.

- On Windows, run `pfw tunnel enable ssh`.

Raised by: tunnel module

### PFW511

**The SSH agent pipe belongs to another user.** Its owner is not you, SYSTEM or Administrators. Another program may have
created the pipe to pose as the agent, so the broker sent nothing to it.

- Find and close the program that created the pipe, then start your agent again.
- If you used `pfw tunnel enable ssh --pipe`, check the name.

Raised by: tunnel module

## 6xx: Prompt and cache

`gpg` receives a standard GnuPG error in these cases; the code appears only in the diagnostics.

### PFW601

**Windows could not show the prompt.** Windows Security returned an error instead of an answer.

- Sign in to the Windows desktop and unlock it. Remote or service sessions without a desktop cannot show the prompt.

Raised by: Windows

### PFW602

**The prompt process failed.** `pfw.exe` shows each passphrase window in a separate process, which could not start or
ended early.

- Try again. If it repeats, check whether security software is blocking `pfw.exe`.

Raised by: Windows

### PFW603

**The passphrase is too long.** The limit is 4096 bytes in UTF-8. The passphrase is refused, never shortened.

- Use a shorter passphrase.

Raised by: Windows

### PFW604

**The Windows Hello cache could not be used.** The verification was cancelled or failed, or the passkey was removed.

- Type the passphrase normally; signing still works.
- If it repeats, run `pfw cache clear`. The next passphrase you choose to save creates a new passkey.

Raised by: Windows

## 7xx: Modules

These codes come from the part of `pfw` that finds, installs and starts [modules](modules.md).

### PFW701

**A module manifest or report is invalid.** The `module.json` in the module directory is missing, is not valid JSON,
names another module, names an executable that is not a plain file name in that directory, or declares a malformed
protocol; or the module answered `pfw doctor` with something that is not a report.

- Reinstall it: `pfw module install <name>`.
- For a module in `PFW_MODULES_DIR`, reinstall it with the package manager that provides it.

Raised by: core

### PFW702

**A module is not compatible with this `pfw`.** Each module declares the version of the module contract it was built
for, and `pfw` supports a range of them. A module outside that range is neither installed nor started.

- If the module is older than `pfw`: `pfw module update <name>`.
- If the module needs a newer `pfw`: update `pfw` first.
- `pfw module install <name>` picks the newest release this `pfw` supports; `<name>@<version>` of an incompatible
  release is refused before anything is downloaded.

Raised by: core

### PFW703

**The module is not installed or not published.** No installed module has this name, no installed module declares the
protocol a channel asked for, or no release of the module has a build for this system.

- `pfw module list` shows the installed modules.
- `pfw module install <name>` installs one.
- On Windows, the broker records this code when the module is removed while a client is connecting; the client only sees
  the connection close. When no module served the protocol to begin with, the code is [PFW303](#pfw303).

Raised by: core

### PFW704

**A module could not be downloaded.** The list of releases, the `module.json` of the release or the module file could
not be fetched over HTTPS, or the file is larger than a module can be.

- Check the connection and try again.
- Or download the module file and the `module.json` of the release into one directory and run
  `pfw module install --path <file>`.

Raised by: core

### PFW705

**A module file failed verification.** Its SHA-256 does not match the `module.json` of its release, or, on Windows,
its Authenticode signature is missing, invalid, or from another publisher than `pfw.exe`. Nothing was installed and the
file was never run.

- Download it again from the release page.
- `--allow-unverified` skips these checks; use it only with `--path` for a module you built yourself.

Raised by: core

### PFW706

**This module belongs to a package manager.** It is installed in `PFW_MODULES_DIR`, which `pfw` lists but never
changes, so `pfw module install`, `update` and `remove` refuse it.

- Update or remove it with the package manager that installed it.

Raised by: core

### PFW707

**A module did not finish in time.** It did not answer `pfw doctor` within 10 seconds, or, on Windows, it kept running
for 30 seconds after its session ended. `pfw` stopped it.

- Update it: `pfw module update <name>`.
- If it repeats, run it with `PFW_VERBOSE=1` to see where it stops.

Raised by: core

## 9xx: General

### PFW900

**Unexpected error.** The program hit a condition it does not handle.

- Try again with `PFW_VERBOSE=1`.
- If it repeats, [open an issue](https://github.com/baliestri/pinentry-for-windows/issues) with the complete message,
  the command and the output of `--version`. Remove user names from paths if you prefer.

Raised by: core

### PFW901

**A file or directory could not be accessed.** It does not exist, is in use, or your user has no permission.

- Check the path shown in the `why` line and its permissions.
- Do not run the programs as administrator or root to work around it: files created that way become inaccessible to your
  normal user.

Raised by: core

## Messages from older releases

| Message up to v2.2.1                                          | Usual equivalent                                                             |
| ------------------------------------------------------------- | ---------------------------------------------------------------------------- |
| `Relay unavailable: OpenSslCryptographicException.`           | [PFW209](#pfw209): the certificate file does not exist                       |
| `Relay unavailable: CryptographicException.`                  | [PFW209](#pfw209): the file is empty or is not a certificate                 |
| `Relay unavailable: PlatformNotSupportedException.`           | [PFW106](#pfw106): OpenSSL is missing                                        |
| `Relay unavailable: TimeoutException.`                        | [PFW301](#pfw301): the broker did not answer                                 |
| `Relay agent connection closed: AuthenticationException.`     | [PFW201](#pfw201), [PFW202](#pfw202) or [PFW505](#pfw505)                    |
| `Broker exited immediately with code 1`                       | Run `pfw broker run` to see the error                                        |
