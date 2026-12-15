// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using System.Text;
using PinentryForWindows.Relay.Cli;
using PinentryForWindows.Relay.Relay;

namespace PinentryForWindows.Relay.Tests;

public sealed class AgentServiceManagerTests {
  [Fact]
  public void DefaultSocketPath_prefers_xdg_runtime_dir_and_falls_back_to_tmp_uid() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    RunDefaultSocketPathAssertions();
  }

  [Fact]
  public void Pid_record_and_systemd_unit_format_correctly() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    RunFormattingAssertions();
  }

  [Fact]
  public void Status_returns_stopped_and_cleans_stale_pid_file() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    RunStaleStatusAssertions();
  }

  [SupportedOSPlatform("linux")]
  private static void RunDefaultSocketPathAssertions() {
    Assert.Equal("/run/user/1000/pfw/S.gpg-agent", AgentServiceManager.DefaultSocketPath("/run/user/1000", 1000));
    Assert.Equal("/tmp/pfw-1000/S.gpg-agent", AgentServiceManager.DefaultSocketPath(string.Empty, 1000));
    Assert.Equal("/tmp/pfw-1000/S.gpg-agent", AgentServiceManager.DefaultSocketPath("/mnt/c/temp", 1000));
  }

  [SupportedOSPlatform("linux")]
  private static void RunFormattingAssertions() {
    var record = new AgentServiceManager.AgentPidRecord(7890, "/run/user/1000/pfw/S.gpg-agent");
    var serialized = AgentServiceManager.SerializePidRecord(record);

    Assert.True(AgentServiceManager.TryParsePidRecord(serialized, out var parsed));
    Assert.Equal(record, parsed);

    var withSsh = record with { SshSocketPath = AgentServiceManager.SshSocketPathFor(record.SocketPath) };
    Assert.Equal("/run/user/1000/pfw/S.ssh-agent", withSsh.SshSocketPath);
    Assert.True(AgentServiceManager.TryParsePidRecord(AgentServiceManager.SerializePidRecord(withSsh), out parsed));
    Assert.Equal(withSsh, parsed);
    Assert.False(AgentServiceManager.TryParsePidRecord("invalid\n", out var _));

    var unit = AgentServiceManager.FormatSystemdUnit("/home/user/.local/bin/pfw-relay",
      "/run/user/1000/pfw/S.gpg-agent", "/home/user/.config/PinentryForWindows/relay", false);
    Assert.DoesNotContain("--ssh", unit, StringComparison.Ordinal);
    Assert.Contains("/relay\" --ssh\n", AgentServiceManager.FormatSystemdUnit("/home/user/.local/bin/pfw-relay",
        "/run/user/1000/pfw/S.gpg-agent", "/home/user/.config/PinentryForWindows/relay", true),
      StringComparison.Ordinal);
    Assert.Equal(RelayDoctorCommand.DoctorSeverity.Ok,
      RelayDoctorCommand.ServiceCheck(unit, "/home/user/.local/bin/pfw-relay").Severity);
    Assert.Equal(RelayDoctorCommand.DoctorSeverity.Warn,
      RelayDoctorCommand.ServiceCheck(unit, "/home/user/.nix-profile/bin/pfw-relay").Severity);

    const string SOCKET = "/run/user/1000/pfw/S.ssh-agent";
    Assert.Equal(RelayDoctorCommand.DoctorSeverity.Info, RelayDoctorCommand.SshCheck(SOCKET, false, SOCKET).Severity);
    Assert.Equal(RelayDoctorCommand.DoctorSeverity.Ok, RelayDoctorCommand.SshCheck(SOCKET, true, SOCKET).Severity);
    Assert.Equal(RelayDoctorCommand.DoctorSeverity.Warn, RelayDoctorCommand.SshCheck(SOCKET, true, null).Severity);
    Assert.Contains(
      "ExecStart=\"/home/user/.local/bin/pfw-relay\" agent run \"/run/user/1000/pfw/S.gpg-agent\" --dir \"/home/user/.config/PinentryForWindows/relay\"",
      unit, StringComparison.Ordinal);
    Assert.Contains("Restart=on-failure", unit, StringComparison.Ordinal);
    Assert.Contains("WantedBy=default.target", unit, StringComparison.Ordinal);
  }

  [SupportedOSPlatform("linux")]
  private static void RunStaleStatusAssertions() {
    var directory = Path.Combine(Path.GetTempPath(), "pfw-svc-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try {
      var pidPath = Path.Combine(directory, "agent-relay.pid");
      File.WriteAllText(pidPath, "999999\n/tmp/pfw-1000/S.gpg-agent\n", Encoding.UTF8);

      var exitCode = AgentServiceManager.Status(directory);

      Assert.Equal(1, exitCode);
      Assert.False(File.Exists(pidPath));
    }
    finally { Directory.Delete(directory, true); }
  }
}
