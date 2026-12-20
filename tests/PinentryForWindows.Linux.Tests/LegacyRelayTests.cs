// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Linux.Commands;

namespace PinentryForWindows.Linux.Tests;

public sealed class LegacyRelayTests {
  [Theory]
  [InlineData("pinentry-program /home/u/.local/bin/pfw-relay\n", true)]
  [InlineData("# pinentry-program /old/pfw-relay\npinentry-program /home/u/.local/bin/pfw\n", false)]
  [InlineData("pinentry-program /nix/store/abc-pfw-relay-2.3.1/bin/pfw-relay\n", true)]
  [InlineData("pinentry-program /home/u/.local/bin/pfw-relay-linux-x86_64\n", true)]
  [InlineData("pinentry-program /home/u/.local/bin/pfw-relay-linux-aarch64\n", true)]
  [InlineData("pinentry-program /home/u/.local/bin/pfw\n", false)]
  [InlineData("# pinentry-program /home/u/.local/bin/pfw-relay-linux-x86_64\n", false)]
  [InlineData("pinentry-program /home/u/.local/bin/pfw-relay-linux-x86_64.bak\n", false)]
  [InlineData("default-cache-ttl 600\n", false)]
  public void Detects_gpg_agent_conf_still_pointing_at_pfw_relay(string content, bool expected) {
    if (OperatingSystem.IsLinux()) {
      Assert.Equal(expected, RelayDiagnostics.PointsToLegacyRelay(content));
    }
  }

  [Fact]
  public void Legacy_unit_lives_in_the_user_systemd_directory() {
    if (OperatingSystem.IsLinux()) {
      Assert.Equal(Path.Combine("/home/u", ".config", "systemd", "user", "pfw-agent-relay.service"),
        RelayDiagnostics.LegacyUnitPath("/home/u"));
    }
  }

  [Theory]
  [InlineData("--start-agent")]
  [InlineData("--install-service")]
  [InlineData("--ssh")]
  [InlineData("--agent-socket", "/run/user/1000/pfw/S.gpg-agent")]
  public async Task Configure_rejects_the_agent_options_of_pfw_relay_2(params string[] args) {
    if (OperatingSystem.IsLinux()) {
      Assert.Equal(2, await ConfigureWorkflow.RunAsync(args, "/nonexistent/pfw-relay-identity",
        TestContext.Current.CancellationToken));
    }
  }
}
