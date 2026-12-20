// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;

namespace PinentryForWindows.Cli.Modules;

/// <summary>A published release before its module.json was read. <see cref="Assets" /> maps file names to addresses.</summary>
public sealed record ModuleReleaseCandidate(
  string Name,
  Version Version,
  bool Prerelease,
  [property: SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "The GitHub release source looks up the address of module.json and of each asset here.")]
  IReadOnlyDictionary<string, Uri> Assets);
