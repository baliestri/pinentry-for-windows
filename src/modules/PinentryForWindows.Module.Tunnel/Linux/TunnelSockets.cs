// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>Where the tunnel listens. The names are the ones pfw-relay 2.x used, so existing setups keep working.</summary>
[SupportedOSPlatform("linux")]
internal static partial class TunnelSockets {
  public static string DefaultDirectory(string? xdgRuntimeDir = null, uint? uid = null) {
    var runtime = xdgRuntimeDir ?? Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
    return !string.IsNullOrWhiteSpace(runtime) && IsUsable(runtime)
      ? Path.Combine(runtime, "pfw")
      : $"/tmp/pfw-{uid ?? NativeGetUid()}";
  }

  public static string PathFor(string directory, TunnelTarget target)
    => Path.Combine(directory, target is TunnelTarget.Ssh ? "S.ssh-agent" : "S.gpg-agent");

  public static void Validate(string path) {
    if (!IsUsable(path)) {
      throw new CodedException(ErrorCode.SocketPathInvalid);
    }
  }

  public static bool IsListening(string path) {
    if (!File.Exists(path)) {
      return false;
    }

    try {
      using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
      probe.Connect(new UnixDomainSocketEndPoint(path));
      return true;
    }
    catch (SocketException) { return false; }
  }

  private static bool IsUsable(string path)
    => path.StartsWith('/') &&
       !string.Equals(path, "/mnt", StringComparison.Ordinal) &&
       !path.StartsWith("/mnt/", StringComparison.Ordinal);

  [LibraryImport("libc", EntryPoint = "getuid")]
  private static partial uint NativeGetUid();
}
