// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Diagnostics;
using PinentryForWindows.Linux.Security;

namespace PinentryForWindows.Linux.Relay;

[SupportedOSPlatform("linux")]
internal static class RelayRunner {
  public static async Task RunAsync(RelayIdentity identity, CancellationToken ct) {
    identity.EnsureReadyToConnect();
    using var clientCertificate = identity.LoadClientCertificate();
    VerboseLog.Write(VerboseEvent.IdentityLoaded);

    var broker = await BrokerConnector.ConnectAsync(identity, clientCertificate, RelayTls.PinentryProtocol, ct)
      .ConfigureAwait(false);
    var session = new BrokerSessionStream(broker);
    await using var sessionScope = session.ConfigureAwait(false);
    try {
      await AssuanRelay.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), session, ct)
        .ConfigureAwait(false);
    }
    catch (Exception error) when (error is IOException or InvalidDataException) {
      throw new CodedException(ErrorCode.ConnectionLost, null, error);
    }

    VerboseLog.Write(VerboseEvent.RelayFinished);
  }
}
