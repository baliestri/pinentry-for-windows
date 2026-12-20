// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Linux.Relay;

/// <summary>Finds the path other programs, such as gpg-agent, must use to start this pfw.</summary>
[SupportedOSPlatform("linux")]
internal static partial class RelayExecutable {
  private const string LAUNCHER_VARIABLE = "PFW_RELAY_LAUNCHER";

  public static string Path => TryGetPath() ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable);

  public static string? TryGetPath()
    => Resolve(Environment.GetEnvironmentVariable(LAUNCHER_VARIABLE), Environment.GetEnvironmentVariable("PATH"),
      Environment.ProcessPath);

  /// <summary>
  ///   The Nix package starts through a wrapper that locates the .NET runtime, so the process path alone does not run
  ///   from gpg-agent. A profile link in PATH is preferred because the store path changes on every upgrade.
  /// </summary>
  internal static string? Resolve(string? launcher, string? searchPath, string? processPath) {
    if (string.IsNullOrWhiteSpace(launcher) ||
        !launcher.StartsWith('/') ||
        RealPath(launcher) is not { } target) {
      return processPath;
    }

    var name = System.IO.Path.GetFileName(launcher);
    return (searchPath ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries)
           .Where(static directory => directory.StartsWith('/'))
           .Select(directory => System.IO.Path.Combine(directory, name))
           .FirstOrDefault(candidate => !string.Equals(candidate, target, StringComparison.Ordinal) &&
                                        string.Equals(RealPath(candidate), target, StringComparison.Ordinal)) ??
           launcher;
  }

  // A Nix profile may link the file or any directory above it, so every component has to be resolved.
  private static string? RealPath(string path) {
    var resolved = NativeRealPath(path, 0);
    if (resolved == 0) {
      return null;
    }

    try { return Marshal.PtrToStringUTF8(resolved); }
    finally { NativeFree(resolved); }
  }

  [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8)]
  private static partial nint NativeRealPath(string path, nint resolvedPath);

  [LibraryImport("libc", EntryPoint = "free")]
  private static partial void NativeFree(nint pointer);
}
