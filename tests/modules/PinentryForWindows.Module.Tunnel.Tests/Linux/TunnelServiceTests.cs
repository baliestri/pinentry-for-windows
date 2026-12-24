// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Module.Tunnel.Config;
using PinentryForWindows.Module.Tunnel.Linux;

namespace PinentryForWindows.Module.Tunnel.Tests.Linux;

public sealed class TunnelServiceTests {
  [Fact]
  public void Pid_record_keeps_which_sockets_are_served() {
    if (OperatingSystem.IsLinux()) {
      AssertRoundTrip();
    }
  }

  [Theory]
  [InlineData("")]
  [InlineData("invalid\n")]
  [InlineData("12\n")]
  [InlineData("-3\n/a\n-\n")]
  public void Damaged_pid_record_is_refused(string content) {
    if (OperatingSystem.IsLinux()) {
      Assert.False(TunnelPidRecord.TryParse(content, out var _));
    }
  }

  [Fact]
  public void Unit_starts_the_module_through_pfw_and_names_no_target() {
    if (OperatingSystem.IsLinux()) {
      AssertUnit();
    }
  }

  [Theory]
  [InlineData(null, true)]
  [InlineData("", true)]
  [InlineData("/tmp/other-agent", true)]
  [InlineData("/run/user/1000/pfw/S.ssh-agent", false)]
  public void Ssh_hint_is_left_out_when_the_variable_is_already_right(string? sshAuthSock, bool shown) {
    if (OperatingSystem.IsLinux()) {
      Assert.Equal(shown, TunnelService.NeedsSshHint("/run/user/1000/pfw/S.ssh-agent", sshAuthSock));
    }
  }

  [Fact]
  public async Task Record_of_a_tunnel_that_is_gone_is_removed() {
    if (OperatingSystem.IsLinux()) {
      await AssertStaleRecordAsync(TestContext.Current.CancellationToken);
    }
  }

  [SupportedOSPlatform("linux")]
  private static void AssertRoundTrip() {
    foreach (var record in new[] {
               new TunnelPidRecord(7, "/run/user/1000/pfw/S.gpg-agent", null),
               new TunnelPidRecord(7, null, "/run/user/1000/pfw/S.ssh-agent"),
               new TunnelPidRecord(7, "/a", "/b")
             }) {
      Assert.True(TunnelPidRecord.TryParse(record.Serialize(), out var parsed));
      Assert.Equal(record, parsed);
    }
  }

  [SupportedOSPlatform("linux")]
  private static void AssertUnit() {
    var unit = TunnelService.FormatUnit("/home/user/.nix-profile/bin/pfw");
    Assert.Contains("ExecStart=\"/home/user/.nix-profile/bin/pfw\" tunnel run\n", unit, StringComparison.Ordinal);
    Assert.Contains("ExecStart=\"/opt/50%%/$$a/\\\"b\\\"/pfw\" tunnel run\n",
      TunnelService.FormatUnit("/opt/50%/$a/\"b\"/pfw"),
      StringComparison.Ordinal);
    Assert.Contains("Restart=on-failure", unit, StringComparison.Ordinal);
    Assert.Contains("WantedBy=default.target", unit, StringComparison.Ordinal);
  }

  [SupportedOSPlatform("linux")]
  private static async Task AssertStaleRecordAsync(CancellationToken ct) {
    var directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;
    try {
      var record = Path.Combine(directory, "tunnel.pid");
      await File.WriteAllTextAsync(record, new TunnelPidRecord(999999, "/a", null).Serialize(), ct)
        .ConfigureAwait(false);
      var service = new TunnelService(new TunnelConfigStore(Path.Combine(directory, "tunnel.json")), directory,
        directory);
      Assert.False(service.TryGetRunning(out var _));
      Assert.Equal(0, await service.StopAsync(ct).ConfigureAwait(false));
      Assert.False(File.Exists(record));
    }
    finally { Directory.Delete(directory, true); }
  }
}
