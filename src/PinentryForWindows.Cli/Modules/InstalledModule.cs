// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>A module whose module.json passed validation and whose executable exists.</summary>
public sealed record InstalledModule(ModuleManifest Manifest, string Directory, bool External) {
  public string Name => Manifest.Name;
  public string ExecutablePath => Path.Combine(Directory, Manifest.Executable);
}
