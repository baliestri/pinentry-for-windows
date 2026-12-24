// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Linux.Relay;

namespace PinentryForWindows.Linux.Modules;

/// <summary>
///   Module locations of the Linux pfw. Executables live in <c>${XDG_DATA_HOME:-~/.local/share}</c>; configuration
///   stays in <c>~/.config/PinentryForWindows/</c>.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class LinuxModules {
  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "pfw module installs into and removes from this root, not only the catalog built here.")]
  public static string ManagedRoot
    => ModuleRoots.LinuxManaged(Environment.GetEnvironmentVariable("XDG_DATA_HOME"),
      Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

  public static ModuleCatalog CreateCatalog()
    => new(ModuleRoots.WithEnvironment(ManagedRoot));

  public static ModuleInstaller CreateInstaller(HttpClient http)
    => new(CreateCatalog(), new GitHubModuleReleaseSource(http), HashOnlyVerifier.Instance, ModuleRuntime.Current);

  /// <summary>The path gpg-agent and units would use, which on Nix is the wrapper, not the process image.</summary>
  public static string CorePath()
    => RelayExecutable.Path;
}
