// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Cache;
using PinentryForWindows.Cli;
using PinentryForWindows.Core.Protocol;
using PinentryForWindows.Diagnostics;
using PinentryForWindows.Transport;
using PinentryForWindows.Ui;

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
      "windows", true, new UiCoordinator(), PinentryPaths.CreateCache(), stop.Token, productVersion, nativeEncoding)
    .ConfigureAwait(false);
  return 0;
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  Console.Error.WriteLine($"Pinentry operation failed: {error.GetType().Name}.");
  return 1;
}
