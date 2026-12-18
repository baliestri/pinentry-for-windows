// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Windows.Broker;

internal static class BrokerTls {
  public static async Task<AuthenticatedBrokerStream> AuthenticateAsync(Stream transport,
    X509Certificate2 serverCertificate, BrokerIdentity identity, CancellationToken ct,
    BrokerOptions? options = null) {
    var enabled = options ?? new BrokerOptions();
    string? origin = null;
    var agentApproved = false;
    var sshApproved = false;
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

        var fingerprint = BrokerIdentity.Fingerprint(publicCertificate);
        var clients = identity.Clients;
        agentApproved = clients.HasGrant(fingerprint, KnownProtocols.GPG_AGENT_EXTRA);
        sshApproved = clients.HasGrant(fingerprint, KnownProtocols.SSH_AGENT);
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
        ApplicationProtocols = OfferedProtocols(enabled)
      }, ct).ConfigureAwait(false);

      if (origin is null) {
        throw new CodedException(ErrorCode.ClientRejectedNotPaired);
      }

      var channel = ResolveChannel(stream.NegotiatedApplicationProtocol, enabled, agentApproved, sshApproved);
      return new AuthenticatedBrokerStream(stream, origin, channel);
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

  private static List<SslApplicationProtocol> OfferedProtocols(BrokerOptions options) {
    var protocols = new List<SslApplicationProtocol> { BrokerProtocols.Pinentry };
    if (options.EnableGpgAgent) {
      protocols.Add(BrokerProtocols.GpgAgentExtra);
    }

    if (options.EnableSshAgent) {
      protocols.Add(BrokerProtocols.SshAgent);
    }

    return protocols;
  }

  private static BrokerChannel ResolveChannel(SslApplicationProtocol negotiated, BrokerOptions options,
    bool agentApproved, bool sshApproved) {
    if (negotiated.Protocol.IsEmpty ||
        negotiated == BrokerProtocols.Pinentry) {
      return BrokerChannel.Pinentry;
    }

    if (negotiated == BrokerProtocols.GpgAgentExtra) {
      if (!options.EnableGpgAgent) {
        throw new CodedException(ErrorCode.AgentForwardingDisabled);
      }

      return agentApproved
        ? BrokerChannel.GpgAgentExtra
        : throw new CodedException(ErrorCode.ClientRejectedNoAgentAccess);
    }

    if (negotiated == BrokerProtocols.SshAgent) {
      if (!options.EnableSshAgent) {
        throw new CodedException(ErrorCode.SshForwardingDisabled);
      }

      return sshApproved
        ? BrokerChannel.SshAgent
        : throw new CodedException(ErrorCode.ClientRejectedNoSshAccess);
    }

    throw new CodedException(ErrorCode.TlsHandshakeFailed);
  }
}
