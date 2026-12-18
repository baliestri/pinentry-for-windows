// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;

namespace PinentryForWindows.Windows.Broker;

internal static class BrokerProtocols {
  public readonly static SslApplicationProtocol Pinentry = new("pfw-pinentry/1");
  public readonly static SslApplicationProtocol GpgAgentExtra = new("pfw-gpg-agent-extra/1");
  public readonly static SslApplicationProtocol SshAgent = new("pfw-ssh-agent/1");
}
