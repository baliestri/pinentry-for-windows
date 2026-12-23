// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>How pfw starts a module: by its full path, never through PATH, with the dispatch variables set.</summary>
public static class ModuleProcess {
  public static ProcessStartInfo CreateStartInfo(InstalledModule module, string corePath,
    IEnumerable<string> arguments) {
    var start = new ProcessStartInfo(module.ExecutablePath) {
      UseShellExecute = false,
      WorkingDirectory = Environment.CurrentDirectory
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);

    // PFW_VERBOSE is inherited with the rest of the environment.
    start.Environment[ModuleEnvironment.CORE_PATH] = corePath;
    start.Environment[ModuleEnvironment.CONTRACT_VERSION] =
      ContractVersion.CURRENT.ToString(CultureInfo.InvariantCulture);
    start.Environment[ModuleEnvironment.COLOR] =
      CliOutput.ColorDisabled ? ModuleEnvironment.COLOR_NEVER : ModuleEnvironment.COLOR_AUTO;
    return start;
  }
}
