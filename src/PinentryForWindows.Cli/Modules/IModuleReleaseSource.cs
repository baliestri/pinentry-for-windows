// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>Where releases come from. Failures to reach it are PFW704; an unreadable module.json is PFW701.</summary>
public interface IModuleReleaseSource {
  [SuppressMessage("ReSharper", "UnusedParameter.Global",
    Justification = "The GitHub release source cancels its HTTPS request with this token.")]
  Task<IReadOnlyList<ModuleReleaseCandidate>> ListAsync(string name, CancellationToken ct);

  [SuppressMessage("ReSharper", "UnusedParameter.Global",
    Justification = "The GitHub release source cancels its HTTPS request with this token.")]
  Task<ModuleRelease> ReadReleaseAsync(ModuleReleaseCandidate candidate, CancellationToken ct);

  [SuppressMessage("ReSharper", "UnusedParameter.Global",
    Justification = "The GitHub release source downloads the asset with this file name.")]
  Task DownloadAsync(ModuleReleaseCandidate candidate, string file, Stream destination, CancellationToken ct);
}
