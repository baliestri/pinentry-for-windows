// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Runtime.Versioning;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>The running tunnel: its process and the sockets it serves, one per line, with "-" for none.</summary>
[SupportedOSPlatform("linux")]
internal readonly record struct TunnelPidRecord(int Pid, string? GpgSocket, string? SshSocket) {
  private const string NONE = "-";

  public string? SocketFor(TunnelTarget target)
    => target is TunnelTarget.Ssh ? SshSocket : GpgSocket;

  public IReadOnlyList<TunnelTarget> Targets() {
    var record = this;
    return Enum.GetValues<TunnelTarget>().Where(target => record.SocketFor(target) is not null).ToArray();
  }

  public string Describe() {
    var record = this;
    return string.Create(CultureInfo.InvariantCulture,
      $"PID {Pid}, {string.Join(", ", Targets().Select(target => $"{target.Name()} at {record.SocketFor(target)}"))}");
  }

  public string Serialize()
    => string.Create(CultureInfo.InvariantCulture, $"{Pid}\n{GpgSocket ?? NONE}\n{SshSocket ?? NONE}\n");

  public static bool TryParse(string content, out TunnelPidRecord record) {
    record = default;
    if (content.Split('\n', StringSplitOptions.RemoveEmptyEntries) is not [var pidText, var gpg, var ssh] ||
        !int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ||
        pid <= 0) {
      return false;
    }

    record = new TunnelPidRecord(pid, gpg is NONE ? null : gpg, ssh is NONE ? null : ssh);
    return true;
  }
}
