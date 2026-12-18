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
  public readonly static SslApplicationProtocol GpgAgentExtraProtocol = new(KnownProtocols.GPG_AGENT_EXTRA);
  public readonly static SslApplicationProtocol SshAgentProtocol = new(KnownProtocols.SSH_AGENT);

  public static async Task<SslStream> AuthenticateAsync(Stream transport, RelayIdentity identity,
    X509Certificate2 clientCertificate, CancellationToken ct, SslApplicationProtocol? applicationProtocol = null) {
    var certificateReceived = false;
    var pinRejected = false;
    var stream = new SslStream(transport, false, (_, certificate, _, _) =>
    {
      certificateReceived = true;
      if (certificate is null) {
        return false;
      }

      var trusted = identity.IsTrustedBroker(certificate);
      pinRejected = !trusted;
      return trusted;
    });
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
        throw new CodedException(RefusedProtocolCode(applicationProtocol.Value));
      }

      return stream;
    }
    catch (Exception error) {
      await stream.DisposeAsync().ConfigureAwait(false);
      if (error is not (AuthenticationException or IOException or SocketException)) {
        throw;
      }

      // The broker refuses a protocol it does not serve before presenting its certificate. .NET does not expose that
      // alert reliably, so a requested protocol and no certificate identify it.
      var code = applicationProtocol is not null && !certificateReceived
        ? RefusedProtocolCode(applicationProtocol.Value)
        : ErrorCode.TlsHandshakeFailed;
      throw new CodedException(pinRejected ? ErrorCode.BrokerMismatch : code, null, error);
    }
  }

  private static ErrorCode RefusedProtocolCode(SslApplicationProtocol protocol)
    => protocol == SshAgentProtocol ? ErrorCode.SshForwardingDisabled : ErrorCode.AgentForwardingDisabled;
}
