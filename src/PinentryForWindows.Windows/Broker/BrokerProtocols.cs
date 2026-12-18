// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Windows.Broker;

internal static class BrokerProtocols {
  public readonly static SslApplicationProtocol Pinentry = new(KnownProtocols.PINENTRY);
  public readonly static SslApplicationProtocol GpgAgentExtra = new(KnownProtocols.GPG_AGENT_EXTRA);
  public readonly static SslApplicationProtocol SshAgent = new(KnownProtocols.SSH_AGENT);
}
