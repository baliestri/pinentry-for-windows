// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Linux;

namespace PinentryForWindows.Module.Tunnel.Tests.Linux;

public sealed class LinuxChecksTests {
  private const string SOCKET = "/run/user/1000/pfw/S.ssh-agent";

  [Fact]
  public void Ssh_auth_sock_must_point_to_a_served_socket() {
    if (OperatingSystem.IsLinux()) {
      AssertSsh();
    }
  }

  [Fact]
  public void Gpg_forwarding_reports_each_state() {
    if (OperatingSystem.IsLinux()) {
      AssertForwarding();
    }
  }

  [SupportedOSPlatform("linux")]
  private static void AssertSsh() {
    Assert.Equal(ModuleCheckState.Info, LinuxChecks.SshSocket(null, SOCKET).State);
    Assert.Equal(ModuleCheckState.Ok, LinuxChecks.SshSocket(SOCKET, SOCKET).State);
    Assert.Equal(ModuleCheckState.Warn, LinuxChecks.SshSocket(SOCKET, "/tmp/other").State);

    var unset = LinuxChecks.SshSocket(SOCKET, null);
    Assert.Equal(ModuleCheckState.Warn, unset.State);
    Assert.Contains($"export SSH_AUTH_SOCK=\"{SOCKET}\"", unset.Detail, StringComparison.Ordinal);
  }

  [SupportedOSPlatform("linux")]
  private static void AssertForwarding() {
    var directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;
    try {
      var agent = Path.Combine(directory, "S.gpg-agent");
      var tunnel = Path.Combine(directory, "tunnel.sock");
      Assert.Equal(ModuleCheckState.Info, LinuxChecks.Forwarding(directory, agent, tunnel).State);

      File.WriteAllText(Path.Combine(directory, "gpg-agent.conf"), "no-autostart\n");
      Assert.Equal(ModuleCheckState.Fail, LinuxChecks.Forwarding(directory, agent, tunnel).State);

      File.Delete(Path.Combine(directory, "gpg-agent.conf"));
      File.WriteAllText(Path.Combine(directory, "gpg.conf"), "no-autostart\n");
      Assert.Equal(ModuleCheckState.Warn, LinuxChecks.Forwarding(directory, agent, tunnel).State);
      Assert.Equal(ModuleCheckState.Warn, LinuxChecks.Forwarding(directory, agent, null).State);

      Assert.True(GnuPgForwarding.TryLink(agent, tunnel));
      Assert.Equal(ModuleCheckState.Ok, LinuxChecks.Forwarding(directory, agent, tunnel).State);
    }
    finally { Directory.Delete(directory, true); }
  }
}
