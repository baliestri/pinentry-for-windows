// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.IO.Pipes;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Config;
using PinentryForWindows.Module.Tunnel.Windows;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

/// <summary>Only explicit locations are checked here, so that GnuPG is never asked for its directories.</summary>
public sealed class WindowsChecksTests {
  [Fact]
  public async Task Ssh_pipe_is_ok_only_while_an_agent_serves_it() {
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    var missing = WindowsChecks.SshPipe(name);
    Assert.Equal((ModuleCheckState.Warn, 509), (missing.State, missing.Code));

    await using var server = new NamedPipeServerStream(name);
    Assert.Equal(ModuleCheckState.Ok, WindowsChecks.SshPipe(name).State);
  }

  [Fact]
  public async Task Socket_given_by_the_user_must_exist() {
    var path = Path.GetTempFileName();
    var config = new TunnelConfig(true, GpgSocket: path);
    try { Assert.Equal(ModuleCheckState.Ok, (await GpgAsync(config)).State); }
    finally { File.Delete(path); }

    // The tunnel starts gpg-agent only when it uses the usual socket.
    var missing = await GpgAsync(config);
    Assert.Equal((ModuleCheckState.Warn, 503), (missing.State, missing.Code));
  }

  [Fact]
  public async Task Disabled_targets_are_information_not_problems() {
    var checks = await WindowsChecks.RunAsync(new TunnelConfig(), TestContext.Current.CancellationToken);
    Assert.Equal(2, checks.Count);
    Assert.All(checks, static check => Assert.Equal(ModuleCheckState.Info, check.State));
  }

  private static async Task<ModuleDoctorItem> GpgAsync(TunnelConfig config)
    => (await WindowsChecks.RunAsync(config, TestContext.Current.CancellationToken).ConfigureAwait(false))[0];
}
