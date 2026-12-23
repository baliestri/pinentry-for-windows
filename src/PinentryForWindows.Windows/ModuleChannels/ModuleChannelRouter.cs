// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.ModuleChannels;

/// <summary>
///   Decides whether an authenticated session for a module protocol reaches its module: the client needs a grant for
///   that protocol and an installed tunnel-host module must declare it. A refusal is a code for the broker log only.
/// </summary>
internal sealed class ModuleChannelRouter(ModuleCatalog catalog, ClientRegistry clients, ModuleSessionHost host) {
  /// <summary>Read from disk for each connection, so installing a module needs no broker restart.</summary>
  public IReadOnlyList<SslApplicationProtocol> OfferedProtocols()
    => catalog.Protocols(ModuleCapabilities.TUNNEL_HOST)
      .Select(static protocol => new SslApplicationProtocol(protocol)).ToArray();

  public Task RunAsync(Stream channel, string protocol, string originLabel, string fingerprint,
    CancellationToken ct) {
    if (!clients.HasGrant(fingerprint, protocol)) {
      throw new CodedException(ErrorCode.ClientRejectedNoGrant);
    }

    var module = catalog.FindByProtocol(protocol, ModuleCapabilities.TUNNEL_HOST) ??
                 throw new CodedException(ErrorCode.ModuleNotFound);
    return host.RunAsync(module, protocol, originLabel, channel, ct);
  }
}
