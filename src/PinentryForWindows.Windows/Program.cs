// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Core.Protocol;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Commands;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.Transport;
using PinentryForWindows.Windows.Ui;

if (args is ["--ui-helper", var _, var _]) {
  return await UiHelper.RunAsync(args[1], args[2]).ConfigureAwait(false);
}

// Lives as long as the process: Ctrl+C can still arrive while Main returns, when a disposed source would throw.
var stop = new CancellationTokenSource();
var product = ProductInfo.FromAssembly(typeof(PinentryPaths).Assembly, "pfw",
  "Native GnuPG pinentry for Windows and WSL2");
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  if (args.Length != 0) {
    VerboseLog.Write(VerboseEvent.CommandStarted);
    return await AppCommands.CreateRegistry(product).RunAsync(args, stop.Token).ConfigureAwait(false);
  }

  VerboseLog.Write(VerboseEvent.LocalSessionStarted);
  Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
  var nativeEncoding = Encoding.GetEncoding(0, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
  await PinentryProtocol.RunAsync(new StandardIoDuplexStream(Console.OpenStandardInput(), Console.OpenStandardOutput()),
      "windows", true, new UiCoordinator(static code => ErrorReporter.Report(code)),
      PinentryPaths.CreateCache(static code => ErrorReporter.Report(code)), stop.Token, product.Version,
      nativeEncoding)
    .ConfigureAwait(false);
  return 0;
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  // In pinentry mode stderr belongs to gpg-agent, so only fixed text is written.
  ErrorReporter.Report(error, args.Length != 0);
  return error is CodedException { Code: ErrorCode.InvalidValue } ? 2 : 1;
}
