// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace PinentryForWindows.Cli.Modules;

/// <summary>The runtime identifier that selects a release asset: win-x64, win-arm64, linux-x64 or linux-arm64.</summary>
public static class ModuleRuntime {
  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "pfw module install and update pick the release asset built for the running system.")]
  public static string? Current
    => Identify(OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), RuntimeInformation.OSArchitecture);

  public static string? Identify(bool windows, bool linux, Architecture architecture) {
    var system = windows ? "win" : linux ? "linux" : null;
    var processor = architecture switch {
      Architecture.X64 => "x64",
      Architecture.Arm64 => "arm64",
      var _ => null
    };
    return system is null || processor is null ? null : system + "-" + processor;
  }
}
