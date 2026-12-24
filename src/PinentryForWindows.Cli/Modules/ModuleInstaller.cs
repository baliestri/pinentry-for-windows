// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Installs, updates and removes modules in the managed root. A file is checked against the SHA-256 of its release
///   and by the platform verifier before it is made executable or moved into place, so nothing downloaded runs before
///   that. Modules in the external root are never changed.
/// </summary>
public sealed class ModuleInstaller(
  ModuleCatalog catalog,
  IModuleReleaseSource source,
  IExecutableVerifier verifier,
  string? runtime) {
  private readonly ModuleStore _store = new(catalog.Roots.Managed);

  public async Task<InstalledModule> InstallAsync(string name, string? version, CancellationToken ct) {
    CheckName(name);
    RefuseExternal(name);
    var (candidate, release) = await ChooseAsync(name, version, ct).ConfigureAwait(false);
    return await InstallReleaseAsync(candidate, release, ct).ConfigureAwait(false);
  }

  /// <summary>
  ///   Installs a file already on disk. The module.json of its release must be next to it; without
  ///   <paramref name="allowUnverified" /> the file must match its checksum and pass the platform verifier.
  /// </summary>
  public async Task<InstalledModule> InstallFromFileAsync(string file, string? expectedName, bool allowUnverified,
    CancellationToken ct) {
    var path = Path.GetFullPath(file);
    if (!File.Exists(path)) {
      throw new CodedException(ErrorCode.FileAccessFailed, path);
    }

    var release = await ReadReleaseFileAsync(
      Path.Combine(Path.GetDirectoryName(path) ?? ".", ModuleCatalog.MANIFEST_FILE), ct).ConfigureAwait(false);
    CheckRelease(release, release.Name, null);
    if (expectedName is not null &&
        !string.Equals(expectedName, release.Name, StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.InvalidValue, "the name does not match the module.json next to the file");
    }

    RefuseExternal(release.Name);
    if (!ContractVersion.IsSupported(release.ContractVersion)) {
      throw new CodedException(ErrorCode.ModuleContractIncompatible,
        ModuleCatalog.ContractDetail(release.ContractVersion));
    }

    string? sha256 = null;
    if (!allowUnverified) {
      if (runtime is null ||
          !release.Assets.TryGetValue(runtime, out var asset)) {
        throw new CodedException(ErrorCode.ModuleVerificationFailed,
          "the module.json next to the file has no checksum for this system");
      }

      sha256 = asset.Sha256;
    }

    return await StageAndCommitAsync(release, async (destination, token) =>
    {
      var input = File.OpenRead(path);
      await using (input.ConfigureAwait(false)) {
        await input.CopyToAsync(destination, token).ConfigureAwait(false);
      }
    }, sha256, ct).ConfigureAwait(false);
  }

  public async Task<IReadOnlyList<ModuleUpdate>> UpdateAsync(string? name, CancellationToken ct) {
    IReadOnlyList<ModuleListing> targets;
    if (name is null) {
      targets = catalog.List().Where(static listing => !listing.External).ToArray();
    }
    else {
      CheckName(name);
      RefuseExternal(name);
      targets = catalog.List()
        .Where(listing => !listing.External && string.Equals(listing.Name, name, StringComparison.Ordinal))
        .ToArray();
      if (targets.Count == 0) {
        throw new CodedException(ErrorCode.ModuleNotFound, "this module is not installed");
      }
    }

    var updates = new List<ModuleUpdate>();
    foreach (var listing in targets) {
      var installed = listing.Module?.Manifest.Version;
      var (candidate, release) = await ChooseAsync(listing.Name, null, ct).ConfigureAwait(false);
      if (installed is not null &&
          ModuleVersion.TryParse(installed, out var current) &&
          candidate.Version <= current) {
        updates.Add(new ModuleUpdate(listing.Name, installed, null));
        continue;
      }

      await InstallReleaseAsync(candidate, release, ct).ConfigureAwait(false);
      updates.Add(new ModuleUpdate(listing.Name, installed, release.Version));
    }

    return updates;
  }

  public void Remove(string name) {
    CheckName(name);
    RefuseExternal(name);
    if (!Directory.Exists(Path.Combine(_store.Root, name))) {
      throw new CodedException(ErrorCode.ModuleNotFound, "this module is not installed");
    }

    using var guard = _store.Lock();
    _store.Remove(name);
  }

  private async Task<(ModuleReleaseCandidate Candidate, ModuleRelease Release)> ChooseAsync(string name,
    string? version, CancellationToken ct) {
    var candidates = await source.ListAsync(name, ct).ConfigureAwait(false);
    if (version is not null) {
      if (!ModuleVersion.TryParse(version, out var wanted)) {
        throw new CodedException(ErrorCode.InvalidValue, "a version looks like 1.2.3");
      }

      var chosen = candidates.FirstOrDefault(candidate => candidate.Version == wanted) ??
                   throw new CodedException(ErrorCode.ModuleNotFound, "no release of this module has that version");
      var release = await ReadCheckedAsync(chosen, ct).ConfigureAwait(false);
      return ContractVersion.IsSupported(release.ContractVersion)
        ? (chosen, release)
        : throw new CodedException(ErrorCode.ModuleContractIncompatible,
          ModuleCatalog.ContractDetail(release.ContractVersion));
    }

    int? incompatible = null;
    foreach (var candidate in candidates.Where(static candidate => !candidate.Prerelease)
               .OrderByDescending(static candidate => candidate.Version)) {
      var release = await ReadCheckedAsync(candidate, ct).ConfigureAwait(false);
      if (ContractVersion.IsSupported(release.ContractVersion)) {
        return (candidate, release);
      }

      incompatible ??= release.ContractVersion;
    }

    throw incompatible is { } contract
      ? new CodedException(ErrorCode.ModuleContractIncompatible, ModuleCatalog.ContractDetail(contract))
      : new CodedException(ErrorCode.ModuleNotFound, "no release of this module is published");
  }

  private async Task<ModuleRelease> ReadCheckedAsync(ModuleReleaseCandidate candidate, CancellationToken ct) {
    var release = await source.ReadReleaseAsync(candidate, ct).ConfigureAwait(false);
    CheckRelease(release, candidate.Name, candidate.Version);
    return release;
  }

  private Task<InstalledModule> InstallReleaseAsync(ModuleReleaseCandidate candidate, ModuleRelease release,
    CancellationToken ct) {
    if (runtime is null ||
        !release.Assets.TryGetValue(runtime, out var asset)) {
      throw new CodedException(ErrorCode.ModuleNotFound, "this release has no build for this system");
    }

    return StageAndCommitAsync(release,
      (destination, token) => source.DownloadAsync(candidate, asset.File, destination, token), asset.Sha256, ct);
  }

  private async Task<InstalledModule> StageAndCommitAsync(ModuleRelease release,
    Func<Stream, CancellationToken, Task> write, string? sha256, CancellationToken ct) {
    using var guard = _store.Lock();
    _store.Sweep();
    var staging = _store.CreateStaging();
    try {
      var executable = ModuleName.ExecutableFor(release.Name, OperatingSystem.IsWindows());
      var target = Path.Combine(staging, executable);
      var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
      await using (file.ConfigureAwait(false)) {
        await write(file, ct).ConfigureAwait(false);
      }

      if (sha256 is not null) {
        await VerifyChecksumAsync(target, sha256, ct).ConfigureAwait(false);
        verifier.Verify(target);
      }

      await WriteManifestAsync(Path.Combine(staging, ModuleCatalog.MANIFEST_FILE), release.ToManifest(executable), ct)
        .ConfigureAwait(false);
      if (!OperatingSystem.IsWindows()) {
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                     UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead |
                                     UnixFileMode.OtherExecute);
      }

      return ModuleCatalog.Load(_store.Commit(release.Name, staging), release.Name, false);
    }
    catch {
      ModuleStore.DeleteQuietly(staging);
      throw;
    }
  }

  private static async Task VerifyChecksumAsync(string path, string expected, CancellationToken ct) {
    byte[] actual;
    var stream = File.OpenRead(path);
    await using (stream.ConfigureAwait(false)) {
      actual = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
    }

    byte[] wanted;
    try { wanted = Convert.FromHexString(expected); }
    catch (FormatException) { wanted = []; }

    if (!CryptographicOperations.FixedTimeEquals(actual, wanted)) {
      throw new CodedException(ErrorCode.ModuleVerificationFailed,
        "the SHA-256 of the file does not match module.json");
    }
  }

  private static async Task WriteManifestAsync(string path, ModuleManifest manifest, CancellationToken ct) {
    var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await using (stream.ConfigureAwait(false)) {
      await JsonSerializer.SerializeAsync(stream, manifest, ContractsJsonContext.Default.ModuleManifest, ct)
        .ConfigureAwait(false);
    }
  }

  private static async Task<ModuleRelease> ReadReleaseFileAsync(string path, CancellationToken ct) {
    try {
      var stream = File.OpenRead(path);
      await using (stream.ConfigureAwait(false)) {
        return await JsonSerializer.DeserializeAsync(stream, ContractsJsonContext.Default.ModuleRelease, ct)
                 .ConfigureAwait(false) ??
               throw new JsonException();
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid,
        "the module.json of the release must be next to the file",
        error);
    }
  }

  private static void CheckRelease(ModuleRelease release, string name, Version? version) {
    if (!string.Equals(release.Name, name, StringComparison.Ordinal) ||
        !ModuleName.IsValid(release.Name) ||
        !ModuleVersion.TryParse(release.Version, out var published) ||
        version is not null && published != version ||
        release.Protocols.Any(static protocol => !KnownProtocols.IsWellFormed(protocol) ||
                                                 string.Equals(protocol, KnownProtocols.PINENTRY,
                                                   StringComparison.Ordinal)) ||
        release.Assets.Values.Any(static asset => !ModuleName.IsExecutableName(asset.File))) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "the module.json of the release does not match it");
    }
  }

  private static void CheckName(string name) {
    if (!ModuleName.IsValid(name)) {
      throw new CodedException(ErrorCode.InvalidValue,
        "a module name is lowercase letters, digits and hyphens, such as tunnel");
    }
  }

  private void RefuseExternal(string name) {
    if (catalog.Roots.External is { } external &&
        Directory.Exists(Path.Combine(external, name))) {
      throw new CodedException(ErrorCode.ModuleExternallyManaged);
    }
  }
}
