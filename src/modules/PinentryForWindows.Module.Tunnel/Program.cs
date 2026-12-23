// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel;

if (!OperatingSystem.IsWindows() &&
    !OperatingSystem.IsLinux()) {
  ErrorReporter.Report(ErrorCode.UnsupportedPlatform);
  return 1;
}

// Lives as long as the process: Ctrl+C can still arrive while Main returns, when a disposed source would throw.
var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  // pfw takes --no-color out of the arguments and passes it on in this variable.
  if (string.Equals(Environment.GetEnvironmentVariable(ModuleEnvironment.COLOR), ModuleEnvironment.COLOR_NEVER,
        StringComparison.Ordinal)) {
    args = [.. args, "--no-color"];
  }

  var registry = new CommandRegistry(ProductInfo.FromAssembly(typeof(TunnelTargets).Assembly, "pfw tunnel",
    "Forward gpg-agent and SSH keys from WSL2 to Windows"));
  return await registry.RunAsync(args, stop.Token).ConfigureAwait(false);
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  // The internal modes write to logs owned by other programs, so only fixed text is written there.
  ErrorReporter.Report(error, args is not ["--pfw-session" or "--pfw-doctor", ..]);
  return 1;
}
