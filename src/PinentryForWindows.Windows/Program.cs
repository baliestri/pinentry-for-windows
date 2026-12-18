// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Core.Protocol;
using PinentryForWindows.Errors;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Cli;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.Transport;
using PinentryForWindows.Windows.Ui;

if (args is ["--ui-helper", var _, var _]) {
  return await UiHelper.RunAsync(args[1], args[2]).ConfigureAwait(false);
}

using var stop = new CancellationTokenSource();
var productVersion = typeof(PinentryPaths).Assembly.GetName().Version?.ToString() ?? "unknown";
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  if (args.Length != 0) {
    VerboseLog.Write(VerboseEvent.CommandStarted);
    return await PinentryCli.RunAsync(args, productVersion, stop.Token).ConfigureAwait(false);
  }

  VerboseLog.Write(VerboseEvent.LocalSessionStarted);
  Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
  var nativeEncoding = Encoding.GetEncoding(0, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
  await PinentryProtocol.RunAsync(new StandardIoDuplexStream(Console.OpenStandardInput(), Console.OpenStandardOutput()),
      "windows", true, new UiCoordinator(static code => PfwErrorReporter.Report(code)),
      PinentryPaths.CreateCache(static code => PfwErrorReporter.Report(code)), stop.Token, productVersion,
      nativeEncoding)
    .ConfigureAwait(false);
  return 0;
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  // In pinentry mode stderr belongs to gpg-agent, so only fixed text is written.
  PfwErrorReporter.Report(error, args.Length != 0);
  return error is CodedException { Code: ErrorCode.InvalidValue } ? 2 : 1;
}
