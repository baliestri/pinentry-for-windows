// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Module.Tunnel.Config;
using PinentryForWindows.Module.Tunnel.Windows;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class WindowsCommandsTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  private TunnelConfigStore Store => new(Path.Combine(_directory, "tunnel.json"));

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public void Allow_and_deny_become_grants_of_the_target_protocol() {
    Assert.Equal(["client", "grant", "wsl:arch", KnownProtocols.SSH_AGENT],
      WindowsCommands.GrantArguments("grant", ["wsl:arch", "ssh"])!);
    Assert.Equal(["client", "revoke", "wsl:arch", KnownProtocols.GPG_AGENT_EXTRA],
      WindowsCommands.GrantArguments("revoke", ["wsl:arch", "gpg"])!);
  }

  [Theory]
  [InlineData]
  [InlineData("wsl:arch")]
  [InlineData("wsl:arch", "pinentry")]
  [InlineData("--broker-dir", "ssh")]
  [InlineData("wsl:arch", "ssh", "gpg")]
  public void Anything_else_is_misuse(params string[] args)
    => Assert.Null(WindowsCommands.GrantArguments("grant", args));

  [Theory]
  [InlineData("allow", "grant")]
  [InlineData("deny", "revoke")]
  public async Task Permission_commands_run_pfw_and_give_back_its_exit_code(string name, string verb) {
    var pfw = Path.Combine(_directory, "pfw.exe");
    var previous = Environment.GetEnvironmentVariable(ModuleEnvironment.CORE_PATH);
    Environment.SetEnvironmentVariable(ModuleEnvironment.CORE_PATH, pfw);
    try {
      ProcessStartInfo? started = null;
      var exitCode = await RunAsync(start =>
      {
        started = start;
        return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
          ["/d", "/c", "exit 7"]) { UseShellExecute = false });
      }, name, "wsl:arch", "ssh");

      Assert.Equal(7, exitCode);
      Assert.NotNull(started);
      Assert.Equal(pfw, started.FileName);
      Assert.Equal(["client", verb, "wsl:arch", KnownProtocols.SSH_AGENT], started.ArgumentList);
    }
    finally { Environment.SetEnvironmentVariable(ModuleEnvironment.CORE_PATH, previous); }
  }

  [Theory]
  [InlineData("allow", "wsl:arch")]
  [InlineData("deny", "ssh")]
  [InlineData("status", "ssh")]
  [InlineData("configure", "ssh")]
  public async Task Wrong_arguments_start_nothing_and_change_nothing(params string[] args) {
    Assert.Equal(2, await RunAsync(NoProcess, args));
    Assert.False(File.Exists(Store.Path));
  }

  [Fact]
  public async Task Status_fails_until_a_target_is_enabled() {
    Assert.Equal(1, await RunAsync(NoProcess, "status"));
    Store.Save(Store.Load().With(TunnelTarget.Ssh, true));
    Assert.Equal(0, await RunAsync(NoProcess, "status"));
  }

  [Fact]
  public async Task Configure_with_yes_enables_every_target_and_keeps_the_locations() {
    Store.Save(new TunnelConfig { SshPipe = "other-agent" });
    Assert.Equal(0, await RunAsync(NoProcess, "configure", "--yes"));
    Assert.Equal([TunnelTarget.Gpg, TunnelTarget.Ssh], Store.Load().EnabledTargets());
    Assert.Equal("other-agent", Store.Load().SshPipe);
  }

  private static Process NoProcess(ProcessStartInfo start)
    => throw new InvalidOperationException("this command must not start a process");

  private Task<int> RunAsync(Func<ProcessStartInfo, Process?> start, params string[] args)
    => WindowsCommands.Create(Store, start)
      .Single(command => string.Equals(command.Name, args[0], StringComparison.Ordinal))
      .RunAsync(args[1..], TestContext.Current.CancellationToken);
}
