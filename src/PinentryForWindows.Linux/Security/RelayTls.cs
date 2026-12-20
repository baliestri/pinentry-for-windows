// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Linux.Security;

[SupportedOSPlatform("linux")]
internal static class RelayTls {
  /// <summary>
  ///   The only protocol this pfw offers. A broker from before ALPN negotiates none and still serves pinentry.
  /// </summary>
  public readonly static SslApplicationProtocol PinentryProtocol = new(KnownProtocols.PINENTRY);

  public static async Task<SslStream> AuthenticateAsync(Stream transport, RelayIdentity identity,
    X509Certificate2 clientCertificate, CancellationToken ct) {
    var pinRejected = false;
    var stream = new SslStream(transport, false, (_, certificate, _, _) =>
    {
      if (certificate is null) {
        return false;
      }

      var trusted = identity.IsTrustedBroker(certificate);
      pinRejected = !trusted;
      return trusted;
    });
    try {
      await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
        TargetHost = "pfw-broker",
        ClientCertificates = [clientCertificate],
        EnabledSslProtocols = SslProtocols.Tls13,
        AllowRenegotiation = false,
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        ApplicationProtocols = [PinentryProtocol]
      }, ct).ConfigureAwait(false);
      return stream;
    }
    catch (Exception error) {
      await stream.DisposeAsync().ConfigureAwait(false);
      if (error is not (AuthenticationException or IOException or SocketException)) {
        throw;
      }

      throw new CodedException(pinRejected ? ErrorCode.BrokerMismatch : ErrorCode.TlsHandshakeFailed, null, error);
    }
  }
}
