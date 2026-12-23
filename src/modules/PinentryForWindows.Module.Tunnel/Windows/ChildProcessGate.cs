// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Console;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>The only place where the module starts a process on Windows.</summary>
internal static class ChildProcessGate {
  private readonly static Lock _sync = new();

  public static Process? Start(ProcessStartInfo start) {
    lock (_sync) {
      return Process.Start(start);
    }
  }

  /// <summary>
  ///   In a session, stdin and stdout are the channel to the client. A gpg-agent launched from here must not inherit
  ///   them: it outlives the session and would hold the channel open.
  /// </summary>
  public static void KeepStandardHandles() {
    lock (_sync) {
      foreach (var id in new[] {
                 STD_HANDLE.STD_INPUT_HANDLE, STD_HANDLE.STD_OUTPUT_HANDLE, STD_HANDLE.STD_ERROR_HANDLE
               })
        _ = PInvoke.SetHandleInformation(PInvoke.GetStdHandle(id), (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT, default);
    }
  }
}
