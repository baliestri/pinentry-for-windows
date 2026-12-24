// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>
///   The <c>module.json</c> published with a release: the installed fields except the executable name, plus one asset
///   per runtime identifier (<c>win-x64</c>, <c>win-arm64</c>, <c>linux-x64</c>, <c>linux-arm64</c>).
/// </summary>
public sealed record ModuleRelease(
  string Name,
  string Version,
  int ContractVersion,
  string Description,
  IReadOnlyList<string> Protocols,
  IReadOnlyList<string> Capabilities,
  IReadOnlyDictionary<string, ModuleAsset> Assets) {
  public ModuleManifest ToManifest(string executable)
    => new(Name, Version, ContractVersion, Description, executable, Protocols, Capabilities);
}
