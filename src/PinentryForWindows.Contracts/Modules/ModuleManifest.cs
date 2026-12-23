// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>
///   The <c>module.json</c> of an installed module. Every field is required and unknown fields are ignored, so an
///   additive change keeps the contract version. <see cref="Executable" /> is a file name inside the module directory.
/// </summary>
public sealed record ModuleManifest(
  string Name,
  string Version,
  int ContractVersion,
  string Description,
  string Executable,
  IReadOnlyList<string> Protocols,
  IReadOnlyList<string> Capabilities) {
  public bool Has(string capability)
    => Capabilities.Contains(capability, StringComparer.Ordinal);

  public bool Declares(string protocol)
    => Protocols.Contains(protocol, StringComparer.Ordinal);
}
