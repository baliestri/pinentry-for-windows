// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>Where releases come from. Failures to reach it are PFW704; an unreadable module.json is PFW701.</summary>
public interface IModuleReleaseSource {
  Task<IReadOnlyList<ModuleReleaseCandidate>> ListAsync(string name, CancellationToken ct);

  Task<ModuleRelease> ReadReleaseAsync(ModuleReleaseCandidate candidate, CancellationToken ct);

  Task DownloadAsync(ModuleReleaseCandidate candidate, string file, Stream destination, CancellationToken ct);
}
