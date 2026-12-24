// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Modules;

/// <summary>A published release before its module.json was read. <see cref="Assets" /> maps file names to addresses.</summary>
public sealed record ModuleReleaseCandidate(
  string Name,
  Version Version,
  bool Prerelease,
  IReadOnlyDictionary<string, Uri> Assets);
