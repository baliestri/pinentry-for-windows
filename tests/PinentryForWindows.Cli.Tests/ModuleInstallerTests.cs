// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Text.Json;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleInstallerTests : IDisposable {
  private readonly static byte[] _one = "version one"u8.ToArray();
  private readonly static byte[] _two = "version two"u8.ToArray();
  private readonly FakeModuleRoot _downloads = new();
  private readonly FakeModuleRoot _external = new();
  private readonly FakeModuleRoot _managed = new();
  private readonly LocalReleaseSource _source = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose() {
    _managed.Dispose();
    _external.Dispose();
    _downloads.Dispose();
  }

  [Fact]
  public async Task Installs_the_newest_stable_release_this_pfw_supports() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one)
      .Publish(LocalReleaseSource.Release("1.1.0", _two), _two)
      .Publish(LocalReleaseSource.Release("1.2.0", _two), _two, true)
      .Publish(LocalReleaseSource.Release("2.0.0", _two, ContractVersion.CURRENT + 1), _two);

    var module = await Installer().InstallAsync("fake", null, Ct);

    Assert.Equal("1.1.0", module.Manifest.Version);
    Assert.Equal(FakeModuleRoot.Executable, module.Manifest.Executable);
    Assert.Equal(Path.Combine(_managed.Root, "fake"), module.Directory);
    Assert.Equal(_two, await File.ReadAllBytesAsync(module.ExecutablePath, Ct));
    Assert.Equal([new Version(1, 1, 0)], _source.Downloads);
  }

  [Fact]
  public async Task Requested_version_is_installed_even_when_it_is_a_prerelease() {
    _source.Publish(LocalReleaseSource.Release("1.2.0", _two), _two, true);

    Assert.Equal("1.2.0", (await Installer().InstallAsync("fake", "1.2.0", Ct)).Manifest.Version);
  }

  [Fact]
  public async Task Incompatible_requested_version_is_refused_before_download() {
    _source.Publish(LocalReleaseSource.Release("2.0.0", _two, ContractVersion.CURRENT + 1), _two);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleContractIncompatible,
      () => Installer().InstallAsync("fake", "2.0.0", Ct));
    Assert.Empty(_source.Downloads);
  }

  [Fact]
  public async Task Unpublished_module_or_version_is_pfw703() {
    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound, () => Installer().InstallAsync("fake", null, Ct));
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);
    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound, () => Installer().InstallAsync("fake", "9.9.9", Ct));
  }

  [Fact]
  public async Task Release_without_a_build_for_this_system_is_pfw703() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one, runtime: "other-x64"), _one);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound, () => Installer().InstallAsync("fake", null, Ct));
    Assert.Empty(_source.Downloads);
  }

  [Fact]
  public async Task Wrong_checksum_is_refused_and_leaves_nothing_behind() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one, sha256: Convert.ToHexString(SHA256.HashData(_two))),
      _one);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleVerificationFailed,
      () => Installer().InstallAsync("fake", null, Ct));
    Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(_managed.Root),
      static path => !string.Equals(Path.GetFileName(path), ".lock", StringComparison.Ordinal));
  }

  [Fact]
  public async Task Verifier_failure_is_refused() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleVerificationFailed,
      () => Installer(new RejectingVerifier()).InstallAsync("fake", null, Ct));
    Assert.False(Directory.Exists(Path.Combine(_managed.Root, "fake")));
  }

  [Fact]
  public async Task Reinstalling_replaces_the_previous_version_in_place() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);
    await Installer().InstallAsync("fake", null, Ct);
    _source.Publish(LocalReleaseSource.Release("1.1.0", _two), _two);

    var module = await Installer().InstallAsync("fake", null, Ct);

    Assert.Equal("1.1.0", module.Manifest.Version);
    Assert.Equal(["fake"], Directory.EnumerateDirectories(_managed.Root).Select(Path.GetFileName),
      StringComparer.Ordinal);
  }

  [Fact]
  public async Task Update_installs_newer_releases_and_reports_current_ones() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);
    await Installer().InstallAsync("fake", null, Ct);
    _source.Publish(LocalReleaseSource.Release("1.1.0", _two), _two);

    Assert.Equal(new ModuleUpdate("fake", "1.0.0", "1.1.0"), Assert.Single(await Installer().UpdateAsync(null, Ct)));
    Assert.Equal(new ModuleUpdate("fake", "1.1.0", null), Assert.Single(await Installer().UpdateAsync("fake", Ct)));
  }

  [Fact]
  public async Task Update_or_remove_of_a_module_that_is_not_installed_is_pfw703() {
    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound, () => Installer().UpdateAsync("fake", Ct));
    ErrorAssert.Throws(ErrorCode.ModuleNotFound, () => Installer().Remove("fake"));
  }

  [Fact]
  public async Task Remove_deletes_the_module() {
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);
    await Installer().InstallAsync("fake", null, Ct);

    Installer().Remove("fake");

    Assert.False(Directory.Exists(Path.Combine(_managed.Root, "fake")));
  }

  [Fact]
  public async Task External_modules_are_never_changed() {
    _external.Install(FakeModuleRoot.Manifest());
    _source.Publish(LocalReleaseSource.Release("1.0.0", _one), _one);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleExternallyManaged, () => Installer().InstallAsync("fake", null, Ct));
    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleExternallyManaged, () => Installer().UpdateAsync("fake", Ct));
    ErrorAssert.Throws(ErrorCode.ModuleExternallyManaged, () => Installer().Remove("fake"));
    Assert.True(File.Exists(Path.Combine(_external.Root, "fake", "module.json")));
    Assert.Empty(_source.Downloads);
  }

  [Fact]
  public async Task Malformed_name_is_an_invalid_value()
    => await ErrorAssert.ThrowsAsync(ErrorCode.InvalidValue, () => Installer().InstallAsync("../fake", null, Ct));

  [Fact]
  public async Task Install_from_a_file_checks_the_module_json_next_to_it() {
    var file = WriteDownload(_one, LocalReleaseSource.Release("1.0.0", _one));

    var module = await Installer().InstallFromFileAsync(file, null, false, Ct);

    Assert.Equal(_one, await File.ReadAllBytesAsync(module.ExecutablePath, Ct));
    Assert.Empty(_source.Downloads);
  }

  [Fact]
  public async Task Install_from_a_file_with_another_checksum_needs_allow_unverified() {
    var file = WriteDownload(_two, LocalReleaseSource.Release("1.0.0", _one));

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleVerificationFailed,
      () => Installer().InstallFromFileAsync(file, null, false, Ct));
    var module = await Installer(new RejectingVerifier()).InstallFromFileAsync(file, null, true, Ct);
    Assert.Equal(_two, await File.ReadAllBytesAsync(module.ExecutablePath, Ct));
  }

  [Fact]
  public async Task Install_from_a_file_needs_module_json_next_to_it() {
    var file = WriteDownload(_one, LocalReleaseSource.Release("1.0.0", _one));
    File.Delete(Path.Combine(Path.GetDirectoryName(file)!, "module.json"));

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleManifestInvalid,
      () => Installer().InstallFromFileAsync(file, null, true, Ct));
  }

  [Fact]
  public async Task Install_from_a_file_must_match_the_requested_name() {
    var file = WriteDownload(_one, LocalReleaseSource.Release("1.0.0", _one));

    await ErrorAssert.ThrowsAsync(ErrorCode.InvalidValue,
      () => Installer().InstallFromFileAsync(file, "other", false, Ct));
  }

  private ModuleInstaller Installer(IExecutableVerifier? verifier = null)
    => new(new ModuleCatalog(new ModuleRoots(_managed.Root, _external.Root)), _source,
      verifier ?? HashOnlyVerifier.Instance, LocalReleaseSource.RUNTIME);

  private string WriteDownload(byte[] content, ModuleRelease release) {
    var directory = Path.Combine(_downloads.Root, Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, "module.json"),
      JsonSerializer.Serialize(release, ContractsJsonContext.Default.ModuleRelease));
    var file = Path.Combine(directory, LocalReleaseSource.ASSET);
    File.WriteAllBytes(file, content);
    return file;
  }

  private sealed class RejectingVerifier : IExecutableVerifier {
    public void Verify(string executablePath)
      => throw new CodedException(ErrorCode.ModuleVerificationFailed);
  }
}
