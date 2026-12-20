// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

/// <summary>Releases of modules kept in memory; records every download.</summary>
internal sealed class LocalReleaseSource : IModuleReleaseSource {
  public const string RUNTIME = "test-x64";
  public const string ASSET = "pfw-fake-test-x64";

  private readonly Dictionary<Version, (ModuleReleaseCandidate Candidate, ModuleRelease Release, byte[] Content)>
    _releases = new();

  public List<Version> Downloads { get; } = [];

  public Task<IReadOnlyList<ModuleReleaseCandidate>> ListAsync(string name, CancellationToken ct)
    => Task.FromResult<IReadOnlyList<ModuleReleaseCandidate>>(_releases.Values
      .Where(release => string.Equals(release.Candidate.Name, name, StringComparison.Ordinal))
      .Select(static release => release.Candidate).ToArray());

  public Task<ModuleRelease> ReadReleaseAsync(ModuleReleaseCandidate candidate, CancellationToken ct)
    => Task.FromResult(_releases[candidate.Version].Release);

  public async Task DownloadAsync(ModuleReleaseCandidate candidate, string file, Stream destination,
    CancellationToken ct) {
    Downloads.Add(candidate.Version);
    await destination.WriteAsync(_releases[candidate.Version].Content, ct).ConfigureAwait(false);
  }

  public static ModuleRelease Release(string version, byte[] content, int contractVersion = ContractVersion.CURRENT,
    string? sha256 = null, string runtime = RUNTIME)
    => new("fake", version, contractVersion, "Stand-in module for tests", [FakeModuleRoot.PROTOCOL],
      [ModuleCapabilities.CLI],
      new Dictionary<string, ModuleAsset>(StringComparer.Ordinal) {
        [runtime] = new(ASSET, sha256 ?? Convert.ToHexString(SHA256.HashData(content)))
      });

  public LocalReleaseSource Publish(ModuleRelease release, byte[] content, bool prerelease = false) {
    if (!ModuleVersion.TryParse(release.Version, out var version)) {
      throw new ArgumentException("The release version must be MAJOR.MINOR.PATCH.", nameof(release));
    }

    _releases[version] = (new ModuleReleaseCandidate(release.Name, version, prerelease,
      new Dictionary<string, Uri>(StringComparer.Ordinal)), release, content);
    return this;
  }
}
