// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PinentryForWindows.Windows.Broker;

/// <summary>Registered WSL distributions. Only doctor calls this: the broker never starts wsl.exe while idle.</summary>
internal static class WslDistributions {
  public static IReadOnlyList<string> Parse(ReadOnlySpan<byte> output) {
    var text = Encoding.Unicode.GetString(output).TrimStart('\uFEFF');
    return text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
      .Select(static line => line.Trim('\0', ' ', '\t'))
      .Where(static line => line.Length > 0)
      .ToArray();
  }

  /// <summary>The registered names, or <see langword="null" /> when wsl.exe is missing or fails.</summary>
  public static async Task<IReadOnlyList<string>?> ListAsync(CancellationToken ct) {
    // Never resolve wsl.exe through the application or current directory.
    var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe")) {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    start.ArgumentList.Add("--list");
    start.ArgumentList.Add("--quiet");

    Process? started;
    try {
      lock (ChildProcessGate.Sync) { started = Process.Start(start); }
    }
    catch (Win32Exception) {
      return null;
    }

    using var process = started;
    if (process is null) {
      return null;
    }

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
    deadline.CancelAfter(TimeSpan.FromSeconds(5));
    try {
      using var buffer = new MemoryStream();
      var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
      await process.StandardOutput.BaseStream.CopyToAsync(buffer, deadline.Token).ConfigureAwait(false);
      await stderr.ConfigureAwait(false);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      return process.ExitCode == 0 ? Parse(buffer.ToArray()) : null;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
      if (!process.HasExited) {
        process.Kill(true);
      }

      return null;
    }
    catch (IOException) {
      return null;
    }
  }
}
