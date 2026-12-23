// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Runtime.InteropServices;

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
}
