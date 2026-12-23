// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Config;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class TunnelConfigStoreTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public void Nothing_is_enabled_without_a_file()
    => Assert.Empty(Store().Load().EnabledTargets());

  [Fact]
  public void Saved_configuration_is_read_back() {
    var store = Store();
    var config = new TunnelConfig(SshPipe: "my-agent").With(TunnelTarget.Ssh, true);
    store.Save(config);

    Assert.Equal(config, store.Load());
    Assert.Equal([TunnelTarget.Ssh], store.Load().EnabledTargets());
    if (!OperatingSystem.IsWindows()) {
      Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.Path));
    }
  }

  [Fact]
  public void Missing_fields_mean_the_default_and_unknown_ones_are_ignored() {
    File.WriteAllText(Store().Path, """{ "gpg": true, "later": 1 }""");
    Assert.Equal(new TunnelConfig(true), Store().Load());
  }

  [Theory]
  [InlineData("")]
  [InlineData("null")]
  [InlineData("not json")]
  public void Damaged_file_is_reported_and_kept(string content) {
    File.WriteAllText(Store().Path, content);
    ErrorAssert.Throws(ErrorCode.FileAccessFailed, () => Store().Load());
    Assert.Equal(content, File.ReadAllText(Store().Path));
  }

  private TunnelConfigStore Store()
    => new(Path.Combine(_directory, "tunnel.json"));
}
