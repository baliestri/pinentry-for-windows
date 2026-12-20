// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Where modules are looked up. <see cref="Managed" /> is written by <c>pfw module</c>; <see cref="External" />
///   comes from <c>PFW_MODULES_DIR</c>, is set by packagers and is never written.
/// </summary>
public sealed record ModuleRoots(string Managed, string? External) {
  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "The Windows and Linux hosts build their catalog with it; this library only defines the roots.")]
  public static ModuleRoots WithEnvironment(string managed)
    => new(managed, ExternalFrom(Environment.GetEnvironmentVariable(ModuleEnvironment.MODULES_DIR)));

  /// <summary>A relative or empty value is ignored, so a working directory never becomes a module root.</summary>
  public static string? ExternalFrom(string? value)
    => string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) ? null : Path.GetFullPath(value);

  /// <summary><c>${XDG_DATA_HOME:-~/.local/share}/PinentryForWindows/modules</c>; XDG ignores relative values.</summary>
  public static string LinuxManaged(string? xdgDataHome, string home) {
    var data = !string.IsNullOrWhiteSpace(xdgDataHome) && xdgDataHome.StartsWith('/')
      ? xdgDataHome
      : Path.Combine(home, ".local", "share");
    return Path.Combine(data, "PinentryForWindows", "modules");
  }
}
