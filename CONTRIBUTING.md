# Contributing

This page covers how to build, validate, and send changes. What the program does and how to install it are described
in the [README](README.md).

## Prerequisites

- The .NET 10 SDK. Published executables are Native AOT.
- Windows 11 24H2 or newer with PowerShell 7 (`pwsh`) for the Windows project and its scripts.
- WSL2 for the Linux `pfw`. A Native AOT publish on Linux also needs `clang` and `zlib1g-dev` (or your
  distribution's equivalents).
- [`mise`](https://mise.jdx.dev), which runs the repository tasks in `mise.toml`. Every task is a plain command that also
  works without it.

## Project layout

The source is grouped by responsibility:

| Project                        | Responsibility                                                                         |
| :----------------------------- | :------------------------------------------------------------------------------------- |
| `PinentryForWindows.Contracts` | Error catalog (codes with an owner and retired codes) and the registered protocols.    |
| `PinentryForWindows.Cli`       | Console output, theme, error reporting, and the command registry shared by both `pfw`. |
| `PinentryForWindows.Core`      | Assuan commands and abstractions; no Windows API dependency.                           |
| `PinentryForWindows.Windows`   | Windows executable: broker, paired clients, cache, and UI. Publishes `pfw.exe`.        |
| `PinentryForWindows.Linux`     | Linux connection, identity, and certificate validation. Publishes `pfw`.               |

All of them live under `src/`. Each has a test project under `tests/` with the same name plus `.Tests`. Modules are in
`src/modules/`, with their tests in `tests/modules/`: `PinentryForWindows.Module.Tunnel` publishes `pfw-tunnel` for both
systems from one project, with what is specific to each in `Windows/` and `Linux/`. The helpers in
`tests/Shared/` are linked into the test projects that need them. `tests/PinentryForWindows.FakeModule` builds `pfw-fake`,
a stand-in [module](wiki/modules.md) that the tests install to check dispatch, doctor reports and broker sessions.

Scripts exist only where a task is not enough: `tools/` holds the setup scripts that users download, `tests/scripts/`
their tests and the checks that need a person at the desktop, and `.github/scripts/` what the workflows run. The release
workflow renames the two executables to the architecture-suffixed assets listed in the README
(`pfw-windows-<arch>.exe` and `pfw-linux-<arch>`).

## Versions

No version is written in the repository. `build/Versioning.targets` takes it from Git: a build on a `v*` tag gets that
version, a build after the tag gets the tag plus the commit count and hash (`3.0.0+16.g12ad86d`), and a build without a
matching tag, or outside a Git checkout, gets `0.0.0-dev`. The release workflow passes the version explicitly as
`ReleaseVersion` (`MAJOR.MINOR.PATCH`). `mise run test:version` checks this in a disposable clone.

## Build and test on Windows

Run these from the repository root:

```powershell
mise trust             # once, after reading mise.toml
mise tasks ls
mise run restore
mise run validate      # inspection, cleanup, Debug and Release builds, tests
mise run publish
```

Depending on what you touched, also run:

| Change                                    | Task                                                        |
| :---------------------------------------- | :---------------------------------------------------------- |
| `tools/setup.ps1`, `setup-bridge.ps1`     | `mise run test:installers`                                  |
| `tools/setup-wsl.sh`                      | `mise run test:installers`, in WSL2                         |
| `build/Versioning.targets`                | `mise run test:version`, in WSL2 or another Bash            |
| Prompts, cache, or Windows Hello          | `mise run test:interactive`, with a person at the desktop   |
| What `gpg-agent` receives from the prompt | `mise run test:gpg`, with a person at the desktop           |

The test runner is Microsoft.Testing.Platform, so `dotnet test` takes an explicit `--solution` or `--project`
argument, and VSTest filters do not apply. To run one project, or one test class in it, use `--project` and
`--filter-class`:

```powershell
dotnet test --project tests/PinentryForWindows.Windows.Tests/PinentryForWindows.Windows.Tests.csproj
dotnet test --project tests/PinentryForWindows.Contracts.Tests/PinentryForWindows.Contracts.Tests.csproj `
  --filter-class "PinentryForWindows.Contracts.Tests.ErrorCatalogTests"
```

`test:interactive` and `test:gpg` run `tests/scripts/Test-PinentryForWindows.ps1` with an isolated cache under
`artifacts/`; the second one creates a disposable, passphrase-protected key in a temporary GnuPG home. Use only the
script's dummy passphrase (`teste123` by default). `Get-Help` on the script lists its other checks, such as dialogs and
smart cards. The installer tests use a fake `gpgconf` and never change the primary agent configuration.

## Build and test the Linux pfw

Test the projects that target `net10.0` separately in WSL2; the solution itself targets Windows. Work from a copy
outside `/mnt`, so the `obj/` directories of Windows and Linux builds do not mix:

```bash
mise run test
mise run publish
mise run test:installers
```

Use `publish:arm64` on ARM64. The check of the WSL installer uses a disposable `HOME` and a fake GnuPG executable.

## Build and try the tunnel module

This publishes a local build of the [`tunnel` module](wiki/tunnel.md) for the system you run it on, next to a
`module.json` for that build:

```bash
mise run publish:tunnel   # or publish:tunnel:arm64
```

Install the result with the `pfw` you want to try it with. A local build is not signed, so Windows needs
`--allow-unverified`; on Linux the checksum in `module.json` is enough:

```powershell
pfw module install --allow-unverified --path `
  src\modules\PinentryForWindows.Module.Tunnel\bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\pfw-tunnel.exe
```

```bash
pfw module install --path \
  src/modules/PinentryForWindows.Module.Tunnel/bin/Release/net10.0/linux-x64/publish/pfw-tunnel
```

On Windows, set `PFW_DATA_DIR` to another directory first to keep your real cache, pairings and modules out of it. The
automated tests never use your `gpg-agent`, SSH agent or systemd services, so forwarding itself has to be tried by hand
with the guide of the module.

## What automated tests do not cover

Native Windows Security, Windows Hello, GnuPG, and Hyper-V/vsock need real interactive validation on Windows 11 and
WSL2 in addition to the unit tests. If a change touches those paths, say in the pull request what you exercised by
hand and what you did not.

The release workflow runs the tests and a published-binary smoke check on each native x64 and ARM64 runner before
creating a release. ARM64 remains unverified until those GitHub jobs run. It then Authenticode-signs the two Windows
executables through SSL.com eSigner before promoting the tag; the credentials live in the `release-signing` GitHub
environment, so a fork cannot run the release workflow as is. To exercise the signing step without releasing, run the
`Rehearse release signing` workflow from `develop` with an unpublished version: it builds and signs the same binaries
and leaves them as run artifacts, creating no tag or release.

## Measuring prompt latency

To measure the local `GETPIN` dispatch-to-Windows Security API interval, run `mise run measure:latency`, which publishes a
Windows x64 AOT binary and opens 21 prompts. Cancel every dialog; no password is required. The script reports the first
sample separately, median/p95 over the remaining prompts, and helper allocation/memory samples, then removes its
numeric-only measurement files.

Normal pinentry runs write no timing data; `PFW_LATENCY_LOG` and `PFW_HELPER_METRICS_LOG` enable the respective
diagnostics explicitly with absolute output paths. The latency marker is captured immediately before the native
credential prompt call and written after the dialog returns, so the user's response time is excluded. Helper
allocation is managed allocation during one worker invocation; peak working set and private memory are process-level
measurements.

## Repository conventions

- **Warnings are errors.** `Directory.Build.props` treats compiler and analyzer warnings as errors and applies
  `Meziantou.Analyzer` to every project.
- **Package versions are central.** Put versions in `Directory.Packages.props`, not on a project's `PackageReference`.
  Packages restore from nuget.org only (`NuGet.config`).
- **Code style comes from `.editorconfig`**, including its ReSharper options: two-space indentation and same-line
  opening braces. After changing C# files, run `mise run validate` and review both the cleanup diff and the inspection
  report. The ReSharper tasks cover the C# files changed since the last commit.

- **Interop is generated.** CsWin32 generates Windows interop from `src/PinentryForWindows.Windows/NativeMethods.txt`; edit
  that input, not the generated files under `obj/`.
- **Module contracts have one serializer.** Every JSON document shared with modules goes through `ContractsJsonContext`;
  add new contract types there with `[JsonSerializable]`.
- **Environment variables are listed in `.env.example`.** Update it when `pfw` starts or stops reading one.
- **Diagnostics stay redacted.** Protocol stdout carries Assuan only. Never log passphrases, Assuan payloads, key
  descriptions or grips, or certificate contents.
- **Documentation is in English.** Do not state a validation that was not run.

## Sending changes

- `develop` is the integration branch and `main` holds releases. Branch from `develop` and open pull requests against
  it.
- Write commit messages in the [Conventional Commits](https://www.conventionalcommits.org/) format, for example
  `fix(cache): ...` or `docs(readme): ...`. The changelog is generated from them.
- Add or update tests with a behavior change, and keep the commands above passing.
