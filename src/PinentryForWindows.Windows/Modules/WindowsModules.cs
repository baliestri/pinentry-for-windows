// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Cache;

namespace PinentryForWindows.Windows.Modules;

/// <summary>Module locations of the Windows pfw: <c>%LOCALAPPDATA%\PinentryForWindows\modules</c> or PFW_DATA_DIR.</summary>
internal static class WindowsModules {
  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "pfw module installs into and removes from this root, not only the catalog built here.")]
  public static string ManagedRoot => Path.Combine(PinentryPaths.DataDirectory, "modules");

  public static ModuleCatalog CreateCatalog()
    => new(ModuleRoots.WithEnvironment(ManagedRoot));

  public static ModuleInstaller CreateInstaller(HttpClient http)
    => new(CreateCatalog(), new GitHubModuleReleaseSource(http), new AuthenticodeVerifier(Environment.ProcessPath),
      ModuleRuntime.Current);

  public static string CorePath()
    => Environment.ProcessPath ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable);
}
