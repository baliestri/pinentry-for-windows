// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Windows.Broker;

internal static class BrokerTls {
  public static async Task<AuthenticatedBrokerStream> AuthenticateAsync(Stream transport,
    X509Certificate2 serverCertificate, BrokerIdentity identity, IReadOnlyList<SslApplicationProtocol> moduleProtocols,
    CancellationToken ct) {
    string? origin = null;
    string? fingerprint = null;
    var clientRefused = false;
    var stream = new SslStream(transport, false, (_, certificate, _, _) =>
    {
      clientRefused = true;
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

        fingerprint = BrokerIdentity.Fingerprint(publicCertificate);
        clientRefused = false;
        return true;
      }
      catch (Exception) {
        return false;
      }
    });

    try {
      await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
        ServerCertificate = serverCertificate,
        ClientCertificateRequired = true,
        EnabledSslProtocols = SslProtocols.Tls13,
        AllowRenegotiation = false,
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        ApplicationProtocols = [BrokerProtocols.Pinentry, .. moduleProtocols]
      }, ct).ConfigureAwait(false);

      if (origin is null ||
          fingerprint is null) {
        throw new CodedException(ErrorCode.ClientRejectedNotPaired);
      }

      return new AuthenticatedBrokerStream(stream, origin, fingerprint,
        ServedProtocol(stream.NegotiatedApplicationProtocol, moduleProtocols));
    }
    catch (Exception error) {
      await stream.DisposeAsync().ConfigureAwait(false);
      if (error is not (AuthenticationException or IOException or SocketException)) {
        throw;
      }

      throw new CodedException(clientRefused ? ErrorCode.ClientRejectedNotPaired : ErrorCode.TlsHandshakeFailed,
        null, error);
    }
  }

  /// <summary>Pinentry, or a client from before ALPN; otherwise only a protocol an installed module serves.</summary>
  private static string ServedProtocol(SslApplicationProtocol negotiated,
    IReadOnlyList<SslApplicationProtocol> moduleProtocols) {
    if (negotiated.Protocol.IsEmpty ||
        negotiated == BrokerProtocols.Pinentry) {
      return KnownProtocols.PINENTRY;
    }

    return moduleProtocols.Contains(negotiated)
      ? Encoding.UTF8.GetString(negotiated.Protocol.Span)
      : throw new CodedException(ErrorCode.TlsHandshakeFailed);
  }
}
