// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Doctor;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Commands;

public sealed class PinentryDiagnosticsTests {
  private const string BROKER_DIRECTORY = @"C:\Data\broker";

  // Any existing file works: the check never starts the executable.
  private readonly static string _executable = Environment.ProcessPath!;

  [Fact]
  public void Autostart_from_before_subcommands_is_reported_with_a_fix() {
    var command = $"\"{_executable}\" --broker \"{BROKER_DIRECTORY}\"";
    Assert.Equal(BROKER_DIRECTORY, BrokerProcessManager.LegacyAutostartDirectory(command, _executable));

    var check = PinentryDiagnostics.AutostartCheck(command, _executable);
    Assert.Equal(ErrorCode.AutostartEntryInvalid, check.Code);
    Assert.NotNull(check.FixDescription);
  }

  [Fact]
  public void Current_autostart_is_accepted() {
    var command = BrokerProcessManager.FormatAutostartCommand(_executable, BROKER_DIRECTORY);
    var check = PinentryDiagnostics.AutostartCheck(command, _executable);
    Assert.Equal(DoctorSeverity.Ok, check.Severity);
    Assert.Null(check.FixAsync);
  }

  [Theory]
  [InlineData(" --enable-gpg-agent", false)]
  [InlineData(" --enable-gpg-agent --gpg-extra-socket \"C:\\GnuPG\\S.gpg-agent.extra\"", true)]
  [InlineData(" --enable-ssh-agent --ssh-agent-pipe \"openssh-ssh-agent\"", true)]
  public void Autostart_with_2x_forwarding_options_is_reported_with_a_fix(string options, bool hasLocations) {
    var command = BrokerProcessManager.FormatAutostartCommand(_executable, BROKER_DIRECTORY) + options;
    foreach (var tunnelInstalled in new[] { false, true }) {
      var check = PinentryDiagnostics.AutostartCheck(command, _executable, tunnelInstalled);
      Assert.Equal(DoctorSeverity.Warn, check.Severity);
      Assert.StartsWith("the broker autostart entry still has forwarding options from 2.x", check.Details,
        StringComparison.Ordinal);
      // Someone who already installed the module must not be told to install it.
      Assert.Equal(!tunnelInstalled,
        check.Details.Contains("pfw module install tunnel", StringComparison.Ordinal));
      Assert.Equal(tunnelInstalled, check.Details.Contains("pfw doctor --fix", StringComparison.Ordinal));
      Assert.Equal(hasLocations, check.Details.Contains("pfw tunnel enable gpg --socket", StringComparison.Ordinal));
      Assert.NotNull(check.FixAsync);
    }
  }

  [Fact]
  public void Approvals_from_2x_are_shown_until_they_become_grants() {
    Assert.Equal("grants: none", PinentryDiagnostics.DescribeGrants([], []));
    Assert.Equal("grants: a/1, b/1", PinentryDiagnostics.DescribeGrants(["a/1", "b/1"], []));
    Assert.Equal("grants: none; approved in 2.x: a/1, b/1 (converted when the broker starts)",
      PinentryDiagnostics.DescribeGrants([], ["a/1", "b/1"]));
    Assert.Equal("grants: a/1; approved in 2.x: b/1 (converted when the broker starts)",
      PinentryDiagnostics.DescribeGrants(["a/1"], ["b/1"]));
  }

  [Fact]
  public async Task Forwarding_moves_to_the_tunnel_module() {
    var calls = new List<string>();
    Assert.True(await PinentryDiagnostics.TryEnableTargetsAsync(["gpg", "ssh"], (args, _) =>
    {
      calls.Add(string.Join(' ', args));
      return Task.FromResult<int?>(0);
    }, TestContext.Current.CancellationToken));
    Assert.Equal(["enable gpg", "enable ssh"], calls);
  }

  [Fact]
  public async Task Forwarding_does_not_move_without_the_tunnel_module()
    => Assert.False(await PinentryDiagnostics.TryEnableTargetsAsync(["gpg", "ssh"],
      static (_, _) => Task.FromResult<int?>(null), TestContext.Current.CancellationToken));

  [Fact]
  public async Task Failure_of_the_module_stops_the_repair() {
    var calls = 0;
    var error = await Assert.ThrowsAsync<CodedException>(() => PinentryDiagnostics.TryEnableTargetsAsync(
      ["gpg", "ssh"], (_, _) =>
      {
        calls++;
        return Task.FromResult<int?>(1);
      }, TestContext.Current.CancellationToken));
    Assert.Equal(ErrorCode.FileAccessFailed, error.Code);
    Assert.Equal(1, calls);
  }

  [Fact]
  public void Forwarding_options_of_another_executable_are_left_alone() {
    // That executable may be a 2.x release that still forwards the agents.
    var command = BrokerProcessManager.FormatAutostartCommand(_executable, BROKER_DIRECTORY) + " --enable-ssh-agent";
    var check = PinentryDiagnostics.AutostartCheck(command, @"C:\Other\pfw.exe");
    Assert.Equal(DoctorSeverity.Ok, check.Severity);
  }

  [Fact]
  public void Pairings_of_removed_distributions_are_reported() {
    var expiry = DateTime.UtcNow.AddDays(100);
    PairedClient[] clients = [
      new("aa", "wsl:Ubuntu", expiry, []),
      new("bb", "wsl:archlinux", expiry, []),
      new("cc", "custom", expiry, [])
    ];

    var check = Assert.Single(PinentryDiagnostics.MissingDistributionChecks(clients, ["ubuntu", "Debian"]));
    Assert.Equal(DoctorSeverity.Warn, check.Severity);
    Assert.Equal("distribution archlinux is not installed; remove its pairing with: pfw client remove wsl:archlinux",
      check.Details);
  }

  [Fact]
  public void Old_form_of_another_executable_is_left_alone() {
    // That executable may be an older release that still accepts the old form.
    var command = $"\"{_executable}\" --broker \"{BROKER_DIRECTORY}\"";
    Assert.Null(PinentryDiagnostics.AutostartCheck(command, @"C:\Other\pfw.exe").Code);
  }

  [Fact]
  public void Missing_executable_is_still_reported() {
    var check = PinentryDiagnostics.AutostartCheck(@"""C:\missing\pfw.exe"" broker start ""C:\Data""", _executable);
    Assert.Equal(ErrorCode.AutostartEntryInvalid, check.Code);
    Assert.Contains("missing executable", check.Details, StringComparison.Ordinal);
  }

  [Fact]
  public void Registry_runs_platform_checks_before_the_module_check() {
    var registry =
      PinentryDiagnostics.CreateRegistry(new ProductInfo("pfw", "tests", "3.0.0", "abc1234", "2026-12-20"));

    Assert.Equal(4, registry.Checks.Count);
    Assert.IsType<ModuleDoctorCheck>(registry.Checks[^1]);
  }
}
