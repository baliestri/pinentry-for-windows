// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace PinentryForWindows.Broker;

internal static class BrokerTls {
  public static async Task<AuthenticatedBrokerStream> AuthenticateAsync(Stream transport,
    X509Certificate2 serverCertificate, BrokerIdentity identity, CancellationToken ct,
    bool allowGpgAgentExtra = false) {
    string? origin = null;
    var agentApproved = false;
    var stream = new SslStream(transport, false, (_, certificate, _, _) =>
    {
      if (certificate is null) {
        return false;
      }

      try {
        using var publicCertificate = X509CertificateLoader.LoadCertificate(
          certificate.Export(X509ContentType.Cert));
        origin = identity.OriginFor(publicCertificate);
        if (origin is null) {
          return false;
        }

        agentApproved = identity.IsAgentClientApproved(publicCertificate);
        return true;
      }
      catch (Exception) {
        return false;
      }
    });

    try {
      var protocols = allowGpgAgentExtra
        ? new List<SslApplicationProtocol> { BrokerProtocols.Pinentry, BrokerProtocols.GpgAgentExtra }
        : new List<SslApplicationProtocol> { BrokerProtocols.Pinentry };

      await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
        ServerCertificate = serverCertificate,
        ClientCertificateRequired = true,
        EnabledSslProtocols = SslProtocols.Tls13,
        AllowRenegotiation = false,
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        ApplicationProtocols = protocols
      }, ct).ConfigureAwait(false);

      if (origin is null) {
        throw new AuthenticationException("Client was not paired.");
      }

      var channel = ResolveChannel(stream.NegotiatedApplicationProtocol, allowGpgAgentExtra, agentApproved);
      return new AuthenticatedBrokerStream(stream, origin, channel);
    }
    catch {
      await stream.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  private static BrokerChannel ResolveChannel(SslApplicationProtocol negotiated, bool allowGpgAgentExtra,
    bool agentApproved) {
    if (negotiated.Protocol.IsEmpty ||
        negotiated == BrokerProtocols.Pinentry) {
      return BrokerChannel.Pinentry;
    }

    if (negotiated == BrokerProtocols.GpgAgentExtra) {
      return allowGpgAgentExtra && agentApproved
        ? BrokerChannel.GpgAgentExtra
        : throw new AuthenticationException("Client is not authorized for gpg-agent forwarding.");
    }

    throw new AuthenticationException("Unsupported broker protocol.");
  }
}
