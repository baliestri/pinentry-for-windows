# Contributing

This page covers how to build, validate, and send changes. What the program does and how to install it are described
in the [README](README.md).

## Prerequisites

- The .NET 10 SDK. Published executables are Native AOT.
- Windows 11 24H2 or newer with PowerShell 7 (`pwsh`) for the Windows project and its scripts.
- WSL2 for the Linux `pfw`. A Native AOT publish on Linux also needs `clang` and `zlib1g-dev` (or your
  distribution's equivalents).

## Project layout

The source is grouped by responsibility:

| Project                        | Responsibility                                                                         |
| :----------------------------- | :------------------------------------------------------------------------------------- |
| `PinentryForWindows.Contracts` | Error catalog (codes with an owner and retired codes) and the registered protocols.    |
| `PinentryForWindows.Cli`       | Console output, theme, error reporting, and the command registry shared by both `pfw`. |
| `PinentryForWindows.Core`      | Assuan commands and abstractions; no Windows API dependency.                           |
| `PinentryForWindows.Windows`   | Windows executable: broker, paired clients, cache, and UI. Publishes `pfw.exe`.        |
| `PinentryForWindows.Linux`     | Linux connection, identity, and certificate validation. Publishes `pfw`.               |

All of them live under `src/`. Each has a test project under `tests/` with the same name plus `.Tests`; the helpers in
`tests/Shared/` are linked into the test projects that need them. `tests/PinentryForWindows.FakeModule` builds `pfw-fake`,
a stand-in [module](wiki/modules.md) that the tests install to check dispatch, doctor reports and broker sessions. The PowerShell and Bash validation scripts are in `tests/scripts/`. The release
workflow renames the two executables to the architecture-suffixed assets listed in the README
(`pfw-windows-<arch>.exe` and `pfw-linux-<arch>`).

## Versions

No version is written in the repository. `build/Versioning.targets` takes it from Git: a build on a `v*` tag gets that
version, a build after the tag gets the tag plus the commit count and hash (`2.3.1+16.g12ad86d`), and a build without a
matching tag, or outside a Git checkout, gets `0.0.0-dev`. The release workflow passes the version explicitly as
`ReleaseVersion` (`MAJOR.MINOR.PATCH`). `tests/scripts/Test-ReleaseVersion.sh` checks this in a disposable clone.

## Build and test on Windows

Run these from the repository root:

```powershell
dotnet restore PinentryForWindows.slnx
dotnet test --solution PinentryForWindows.slnx -c Debug
dotnet publish src/PinentryForWindows.Windows/PinentryForWindows.Windows.csproj -c Release -r win-x64
pwsh -NoProfile -File tests/scripts/Test-PinentryForWindows.ps1
pwsh -NoProfile -File tests/scripts/Test-InstallerConfig.ps1
pwsh -NoProfile -File tests/scripts/Test-BridgeSetup.ps1
```

The test runner is Microsoft.Testing.Platform, so `dotnet test` takes an explicit `--solution` or `--project`
argument, and VSTest filters do not apply. To run one project, or one test class in it, use `--project` and
`--filter-class`:

```powershell
dotnet test --project tests/PinentryForWindows.Windows.Tests/PinentryForWindows.Windows.Tests.csproj
dotnet test --project tests/PinentryForWindows.Contracts.Tests/PinentryForWindows.Contracts.Tests.csproj `
  --filter-class "PinentryForWindows.Contracts.Tests.ErrorCatalogTests"
```

The protocol script (`Test-PinentryForWindows.ps1`) defaults to non-interactive checks with an isolated cache under
`artifacts/`. Add `-Interactive -RequireWindowsHelloCache` for Windows Security and Hello checks. Add
`-IncludeGpgKeyTests -IncludeCacheTests -IncludeDecryptTest` to exercise a disposable, passphrase-protected GPG key in a
temporary GnuPG home; use only the script's dummy passphrase (`teste123` by default). The installer test uses a fake
`gpgconf` and never changes the primary agent configuration.

## Build and test the Linux pfw

Test the projects that target `net10.0` separately in WSL2; the solution itself targets Windows. Work from a copy
outside `/mnt`, so the `obj/` directories of Windows and Linux builds do not mix:

```bash
dotnet test --project tests/PinentryForWindows.Contracts.Tests/PinentryForWindows.Contracts.Tests.csproj -c Debug
dotnet test --project tests/PinentryForWindows.Cli.Tests/PinentryForWindows.Cli.Tests.csproj -c Debug
dotnet test --project tests/PinentryForWindows.Core.Tests/PinentryForWindows.Core.Tests.csproj -c Debug
dotnet test --project tests/PinentryForWindows.Linux.Tests/PinentryForWindows.Linux.Tests.csproj -c Debug
dotnet publish src/PinentryForWindows.Linux/PinentryForWindows.Linux.csproj -c Release -r linux-x64
```

Use `linux-arm64` instead of `linux-x64` on ARM64. The WSL installer has an isolated check that uses a disposable
`HOME` and a fake GnuPG executable; it expects the `artifacts/` directory to exist:

```bash
mkdir -p artifacts
bash tests/scripts/Test-InstallerWsl.sh
```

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

To measure the local `GETPIN` dispatch-to-Windows Security API interval, run
`pwsh -NoProfile -File tests/scripts/Measure-PinentryLatency.ps1 -Samples 21` with a published Windows x64 AOT binary available
under `artifacts/release-check-win-x64/`. Cancel every dialog; no password is required. The script reports the first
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
  opening braces. After changing C# files, run the ReSharper command-line tools and review both the cleanup diff and
  the inspection report:

  ```powershell
  jb cleanupcode --profile="Built-in: Full Cleanup" PinentryForWindows.slnx
  jb inspectcode PinentryForWindows.slnx --stdout --format=Text
  ```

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
