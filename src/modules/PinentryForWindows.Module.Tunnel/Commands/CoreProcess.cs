// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Module.Tunnel.Commands;

/// <summary>Calls back the pfw that started this module.</summary>
internal static class CoreProcess {
  public static string Path
    => Environment.GetEnvironmentVariable(ModuleEnvironment.CORE_PATH) is { } path && System.IO.Path.IsPathRooted(path)
      ? path
      : throw new CodedException(ErrorCode.ExecutablePathUnavailable,
        "this program is a module; run it as 'pfw tunnel'");

  public static ProcessStartInfo Command(params string[] arguments)
    => new(Path, arguments) { UseShellExecute = false };
}
