// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Commands;
using PinentryForWindows.Linux.Diagnostics;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;

if (!OperatingSystem.IsLinux()) {
  ErrorReporter.Report(ErrorCode.UnsupportedPlatform);
  return 1;
}

using var stop = new CancellationTokenSource();
var product = ProductInfo.FromAssembly(typeof(RelayIdentity).Assembly, "pfw",
  "GnuPG pinentry for WSL2 that asks on the Windows desktop");
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  VerboseLog.Write(VerboseEvent.CommandStarted);
  switch (args) {
    case []:
      await RelayRunner.RunAsync(new RelayIdentity(RelayDirectory.Default), stop.Token).ConfigureAwait(false);
      return 0;
    case ["--run", var runDir]:
      await RelayRunner.RunAsync(new RelayIdentity(runDir), stop.Token).ConfigureAwait(false);
      return 0;
  }

  return await AppCommands.CreateRegistry(product).RunAsync(args, stop.Token).ConfigureAwait(false);
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  // In pinentry mode stderr belongs to gpg-agent, so only fixed text is written.
  ErrorReporter.Report(error, args is not ([] or ["--run", ..]));
  return 1;
}
