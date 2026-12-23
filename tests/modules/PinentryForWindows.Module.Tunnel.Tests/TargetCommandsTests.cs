// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class TargetCommandsTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public async Task Enable_and_disable_change_only_the_named_target() {
    Assert.Equal(0, await RunAsync("enable", "gpg"));
    Assert.Equal(0, await RunAsync("enable", "ssh"));
    Assert.Equal(0, await RunAsync("disable", "gpg"));
    Assert.Equal([TunnelTarget.Ssh], Store().Load().EnabledTargets());
  }

  [Theory]
  [InlineData("enable")]
  [InlineData("enable", "pinentry")]
  [InlineData("enable", "gpg", "ssh")]
  [InlineData("disable", "ssh", "--pipe", "x")]
  public async Task Misuse_returns_2_and_changes_nothing(params string[] args) {
    Assert.Equal(2, await RunAsync(args));
    Assert.False(File.Exists(Store().Path));
  }

  [Fact]
  public async Task Socket_replaces_the_usual_one_on_windows_only() {
    var socket = Path.Combine(_directory, "S.gpg-agent.extra");
    Assert.Equal(OperatingSystem.IsWindows() ? 0 : 2, await RunAsync("enable", "gpg", "--socket", socket));
    Assert.Equal(OperatingSystem.IsWindows() ? new TunnelConfig(true, GpgSocket: socket) : new TunnelConfig(),
      Store().Load());
    Assert.Equal(2, await RunAsync("enable", "ssh", "--socket", socket));
  }

  [Fact]
  public async Task Pipe_replaces_the_usual_one_on_windows_only() {
    Assert.Equal(OperatingSystem.IsWindows() ? 0 : 2, await RunAsync("enable", "ssh", "--pipe", @"\\.\pipe\mine"));
    Assert.Equal(OperatingSystem.IsWindows() ? new TunnelConfig(Ssh: true, SshPipe: "mine") : new TunnelConfig(),
      Store().Load());
    Assert.Equal(2, await RunAsync("enable", "gpg", "--pipe", "mine"));
    Assert.Equal(2, await RunAsync("enable", "ssh", "--pipe", @"\\server\pipe\mine"));
  }

  [Fact]
  public async Task Enabling_again_keeps_the_chosen_location() {
    var config = new TunnelConfig(GpgSocket: "chosen", SshPipe: "chosen");
    Store().Save(config);
    Assert.Equal(0, await RunAsync("enable", "gpg"));
    Assert.Equal(config with { Gpg = true }, Store().Load());
  }

  private Task<int> RunAsync(params string[] args)
    => TargetCommands.Create(Store()).Single(command => string.Equals(command.Name, args[0], StringComparison.Ordinal))
      .RunAsync(args[1..], TestContext.Current.CancellationToken);

  private TunnelConfigStore Store()
    => new(Path.Combine(_directory, "tunnel.json"));
}
