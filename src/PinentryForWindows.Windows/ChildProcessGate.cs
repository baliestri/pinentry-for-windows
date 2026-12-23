// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Console;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PinentryForWindows.Windows;

/// <summary>
///   Serializes child process creation with the lifetime of inheritable handles. Windows hands every
///   inheritable handle to any child started meanwhile, so an unrelated child must never start while the
///   credential helper's pipe ends are still inheritable in this process.
/// </summary>
internal static class ChildProcessGate {
  public static Lock Sync { get; } = new();

  /// <summary>
  ///   Starts a process that outlives this one, without handing it this program's standard handles. A caller that
  ///   captures the output waits until every copy of its pipes is closed, so it would wait for the child to end.
  /// </summary>
  public static Process? StartBackground(ProcessStartInfo start) {
    lock (Sync) {
      foreach (var id in new[] {
                 STD_HANDLE.STD_INPUT_HANDLE, STD_HANDLE.STD_OUTPUT_HANDLE, STD_HANDLE.STD_ERROR_HANDLE
               })
        // Best-effort: a handle that does not exist cannot be inherited either.
        _ = PInvoke.SetHandleInformation(PInvoke.GetStdHandle(id), (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT,
          default);

      return Process.Start(start);
    }
  }

  /// <summary>Starts a child under the gate, so it never inherits the prompt helper's pipe ends.</summary>
  public static Process? Start(ProcessStartInfo start) {
    lock (Sync) {
      return Process.Start(start);
    }
  }
}
