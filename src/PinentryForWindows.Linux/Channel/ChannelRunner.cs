// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Runtime.Versioning;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Linux.Diagnostics;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;

namespace PinentryForWindows.Linux.Channel;

/// <summary>
///   <c>pfw --channel &lt;alpn&gt;</c>: an authenticated, decrypted channel to the broker on stdin and stdout, for a
///   protocol an installed module declares. Diagnostics go to stderr with fixed text only.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class ChannelRunner {
  public static async Task<int> RunAsync(string protocol, ModuleCatalog catalog, RelayIdentity identity,
    CancellationToken ct) {
    if (Resolve(protocol, catalog) is null) {
      ErrorReporter.Report(ErrorCode.InvalidValue);
      return 2;
    }

    identity.EnsureReadyToConnect();
    using var clientCertificate = identity.LoadClientCertificate();
    VerboseLog.Write(VerboseEvent.IdentityLoaded);
    var broker = await BrokerConnector.ConnectAsync(identity, clientCertificate, new SslApplicationProtocol(protocol),
      ct).ConfigureAwait(false);
    await using (broker.ConfigureAwait(false)) {
      VerboseLog.Write(VerboseEvent.ChannelStarted);
      await ChannelPump.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), broker, ct)
        .ConfigureAwait(false);
    }

    VerboseLog.Write(VerboseEvent.ChannelFinished);
    return 0;
  }

  /// <summary>Null for a malformed or reserved protocol; PFW703 when no tunnel-client module declares it.</summary>
  internal static InstalledModule? Resolve(string protocol, ModuleCatalog catalog) {
    if (!KnownProtocols.IsWellFormed(protocol) ||
        string.Equals(protocol, KnownProtocols.PINENTRY, StringComparison.Ordinal)) {
      return null;
    }

    return catalog.FindByProtocol(protocol, ModuleCapabilities.TUNNEL_CLIENT) ??
           throw new CodedException(ErrorCode.ModuleNotFound);
  }
}
