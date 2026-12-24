# Modules

`pfw` is the core. A module is a separate executable, `pfw-<name>`, released on its own and run by `pfw`. This page
describes how `pfw` finds, installs and starts modules, and the contract a module implements.

The first module is [`tunnel`](tunnel.md), which lets WSL2 use GnuPG and SSH keys that live on Windows. To
install a build of your own, see
[Build and try the tunnel module](../CONTRIBUTING.md#build-and-try-the-tunnel-module).

## Where modules live

| System  | Managed by `pfw module`                                                                         |
| ------- | ----------------------------------------------------------------------------------------------- |
| Windows | `%LOCALAPPDATA%\PinentryForWindows\modules\<name>\`, or `modules\<name>\` inside `PFW_DATA_DIR` |
| Linux   | `${XDG_DATA_HOME:-~/.local/share}/PinentryForWindows/modules/<name>/`                           |

A package manager may set `PFW_MODULES_DIR` to a read-only directory with the same layout. `pfw` looks there first,
lists those modules as external, and refuses to install, update or remove them ([PFW706](errors.md#pfw706)). A
relative path in `PFW_MODULES_DIR` is ignored. `pfw` never searches `PATH` for modules. The Nix flake of this repository
does this with [`pfw.withModules`](#modules-from-nix).

A module name has lowercase letters, digits and hyphens. Each module directory holds the executable and a
`module.json`:

```json
{
  "name": "tunnel",
  "version": "1.0.0",
  "contractVersion": 1,
  "description": "Forwards gpg-agent and SSH between WSL and Windows",
  "executable": "pfw-tunnel.exe",
  "protocols": ["pfw-gpg-agent-extra/1", "pfw-ssh-agent/1"],
  "capabilities": ["cli", "tunnel-host", "doctor"]
}
```

A module is used only when `name` matches its directory, `executable` is a plain file name present in that directory,
every protocol is well formed and is not `pfw-pinentry/1`, and `contractVersion` is one this `pfw` supports. Otherwise
`pfw module list` and `pfw doctor` show [PFW701](errors.md#pfw701) or [PFW702](errors.md#pfw702).

## Commands

```text
pfw module list
pfw module install <name>[@<version>]
pfw module install [<name>] --path <file> [--allow-unverified]
pfw module update [<name>]
pfw module remove <name>
```

- `install <name>` reads the releases of this repository tagged `<name>/v*`, among its 100 most recent ones. It takes
  the newest that is not a prerelease and whose contract this `pfw` supports, and downloads the build for this system.
  `<name>@<version>` installs that release, even a prerelease; an incompatible one is refused before the module is
  downloaded.
- The file must match the SHA-256 in the `module.json` of its release. On Windows it must also carry a valid
  Authenticode signature, from the same publisher as `pfw.exe` when `pfw.exe` is signed. On Linux, HTTPS and the
  checksum are the whole check. A file that fails is never run ([PFW705](errors.md#pfw705)).
- `--path` installs a file already on disk. The `module.json` of its release must be in the same directory.
  `--allow-unverified` skips the checksum and the signature; use it only for a module you built yourself.
- A new version is prepared next to the old one and moved into place, so the two are never mixed. On Windows, stop the
  broker and the module before updating or removing it: a running module keeps its files in use.
- `update` without a name updates every managed module.

### Modules from Nix

The flake of this repository has a package for each module. `pfw.withModules` is `pfw` with the ones you choose:

```nix
inputs.pinentry-for-windows.packages.${system}.pfw.withModules (m: [ m.tunnel ])
```

Install the result instead of `pfw`, and Nix updates the module together with it. NixOS needs this, because the prebuilt
binaries that `pfw module install` downloads do not start there. On other distributions, a `pfw` installed with
`nix profile` can also use `pfw module install tunnel`.

## Running a module

`pfw <name> [args...]` runs a module with the `cli` capability. Built-in commands always win over modules, and
`pfw --help` lists those modules under `Modules:`. Arguments go through unchanged, except `--no-color`, which `pfw`
removes wherever it appears and passes on as `PFW_COLOR`. stdin, stdout and stderr are inherited, and the module's exit
code becomes the exit code of `pfw`. An unknown name is reported as [PFW101](errors.md#pfw101) without repeating it.

Every module started by `pfw` receives these variables:

| Variable               | Value                                                               |
| ---------------------- | ------------------------------------------------------------------- |
| `PFW_CORE_PATH`        | Path to call `pfw` back; on Nix, the wrapper                        |
| `PFW_CONTRACT_VERSION` | The module contract version of this `pfw`                           |
| `PFW_COLOR`            | `never` after `--no-color` or with `NO_COLOR` set, otherwise `auto` |
| `PFW_VERBOSE`          | Inherited unchanged                                                 |

## Capabilities and internal modes

| Capability      | What the module does                                                                 |
| --------------- | ------------------------------------------------------------------------------------ |
| `cli`           | Runs as `pfw <name> ...`                                                             |
| `tunnel-host`   | On Windows, serves broker sessions as `pfw-<name> --pfw-session <protocol> <origin>` |
| `tunnel-client` | On Linux, opens channels with `pfw --channel <protocol>`                             |
| `doctor`        | Answers `pfw-<name> --pfw-doctor` with a report for `pfw doctor`                     |

### Broker sessions (Windows)

Besides `pfw-pinentry/1`, the broker offers every protocol declared by an installed `tunnel-host` module. It reads the
modules again for each connection, so installing one needs no broker restart. When no module serves the protocol, the
secure connection fails on both sides with [PFW303](errors.md#pfw303).

A paired client reaches the module only with a grant for that protocol: `pfw client grant <client> <protocol>`. Without
one, the broker records [PFW409](errors.md#pfw409) and closes the connection. Revoking a grant applies to the next
connection.

The broker starts one module process per session with `--pfw-session <protocol> <origin>`. The origin is a label such as
`wsl:archlinux`; the module never receives the client certificate or its fingerprint. The decrypted channel is the
module's stdin and stdout, and its stderr is discarded.

When either side ends, the broker closes the module's stdin and gives it 30 seconds to exit. After that it stops the
module and records [PFW707](errors.md#pfw707). A module that exits with a code other than zero is recorded as
[PFW406](errors.md#pfw406). Once the module has exited, the broker waits up to one second for its last bytes to reach
the client; a client that is not reading by then can lose them.

### Channels (Linux)

`pfw --channel <protocol>` connects to the broker with the relay identity and asks for that protocol. It works only for
a protocol declared by an installed `tunnel-client` module. stdin and stdout are the channel; errors go to stderr as
fixed text. The channel ends when stdin ends or the broker closes it. A broker that closes before sending anything
refused the session ([PFW304](errors.md#pfw304)).

### What a protocol has to handle

The channel carries bytes and nothing else, so the protocol of a module has to cover two cases:

- **Keep stdin open until the whole answer has arrived.** The channel ends as soon as stdin does, and bytes still on
  their way from the broker are dropped. `printf 'ping\n' | pfw --channel <protocol>` can therefore lose the answer.
- **Mark the end of each message, and report errors inside the protocol.** After the first byte, a lost connection or a
  module that failed on Windows can look like a normal end: `pfw --channel` then exits with `0`, and the failure of the
  module is only in the broker log.

### Doctor reports

`pfw doctor` shows each module in a section of its own. To fill it, `pfw-<name> --pfw-doctor` writes one JSON document
on stdout within 10 seconds:

```json
{
  "contractVersion": 1,
  "checks": [
    { "state": "ok", "title": "gpg-agent extra socket", "detail": "reachable" },
    { "state": "warn", "title": "ssh-agent", "detail": "not running", "code": 509 }
  ]
}
```

`state` is `ok`, `info`, `warn` or `fail`. `detail` and `code` are optional; `code` is shown as `PFWnnn` when `pfw`
knows it. An invalid report becomes a warning with [PFW701](errors.md#pfw701), and a module that does not answer in
time is stopped and shown with [PFW707](errors.md#pfw707).

## Contract versions

Everything above is version `1` of the module contract. Adding an optional field or a new capability keeps the version;
removing something or changing its meaning increments it. Each `pfw` supports a range of versions, and each module
declares the one it was built for.
