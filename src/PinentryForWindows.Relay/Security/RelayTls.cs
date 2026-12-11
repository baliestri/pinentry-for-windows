// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace PinentryForWindows.Relay.Security;

[SupportedOSPlatform("linux")]
internal static class RelayTls {
  public readonly static SslApplicationProtocol GpgAgentExtraProtocol = new("pfw-gpg-agent-extra/1");

  public static async Task<SslStream> AuthenticateAsync(Stream transport, RelayIdentity identity,
    X509Certificate2 clientCertificate, CancellationToken ct, SslApplicationProtocol? applicationProtocol = null) {
    var stream = new SslStream(transport, false,
      (_, certificate, _, _) => certificate is not null && identity.IsTrustedBroker(certificate));
    try {
      var options = new SslClientAuthenticationOptions {
        TargetHost = "pfw-broker",
        ClientCertificates = [clientCertificate],
        EnabledSslProtocols = SslProtocols.Tls13,
        AllowRenegotiation = false,
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck
      };
      if (applicationProtocol is not null) {
        options.ApplicationProtocols = [applicationProtocol.Value];
      }

      await stream.AuthenticateAsClientAsync(options, ct).ConfigureAwait(false);
      if (applicationProtocol is not null &&
          stream.NegotiatedApplicationProtocol != applicationProtocol.Value) {
        throw new AuthenticationException("Broker did not negotiate the requested protocol.");
      }

      return stream;
    }
    catch {
      await stream.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }
}
