// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Core.Abstractions;
using PinentryForWindows.Core.Protocol;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.Ui;

namespace PinentryForWindows.Windows.Broker;

internal sealed class BrokerHost(
  BrokerIdentity identity,
  IPinentryUi ui,
  IPinentryCache cache,
  string productVersion,
  BrokerOptions? options = null,
  BrokerErrorLog? errorLog = null
) {
  private const int MAX_SESSIONS = 8;
  private readonly static TimeSpan _pollInterval = TimeSpan.FromSeconds(2);

  // A VM without the paired distribution running needs wsl.exe to notice it starting; the relay waits 15 s.
  private readonly static TimeSpan _distributionInterval = TimeSpan.FromSeconds(5);
  private readonly ConcurrentDictionary<long, Task> _active = new();
  private readonly BrokerOptions _options = options ?? new BrokerOptions();
  private readonly SshAgentConnector _sshAgent = new(options?.SshAgentPipe);
  private long _nextSession;

  private static async Task RejectExpiredCertificateAsync(DateTime expiry) {
    var now = DateTime.UtcNow;
    if (CertificateLifetime.IsExpired(expiry, now)) {
      // The relay rejects an expired pin, so listening would only produce silent handshake failures.
      throw new CodedException(ErrorCode.BrokerCertificateExpired);
    }

    if (CertificateLifetime.IsExpiringSoon(expiry, now)) {
      await Console.Error.WriteLineAsync(
        $"Broker certificate expires in {CertificateLifetime.DaysLeft(expiry, now)} day(s); " +
        "renew it with: pfw broker renew").ConfigureAwait(false);
    }
  }

  /// <summary>Converts approvals written by releases before 3.0.0 into grants; a failure never stops the broker.</summary>
  private void MigrateLegacyApprovals() {
    try { identity.Clients.MigrateLegacyApprovals(); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      /* The approvals stay in place and are migrated by the next client command or broker start. */
    }
  }

  public async Task RunAsync(CancellationToken ct) {
    using var registration = Registry.LocalMachine
      .OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
                  HyperVEndpoint.ServiceId);

    if (registration is null) {
      throw new CodedException(ErrorCode.HyperVServiceNotRegistered);
    }

    using var serverCertificate = identity.GetOrCreateServerCertificate();
    MigrateLegacyApprovals();
    await RejectExpiredCertificateAsync(serverCertificate.NotAfter.ToUniversalTime()).ConfigureAwait(false);
    using var permits = new SemaphoreSlim(MAX_SESSIONS);
    var waitingForVm = false;

    try {
      while (!ct.IsCancellationRequested) {
        // wsl.exe is only started while a utility VM exists; an idle host costs no child processes.
        var snapshot = WslVmPresence.Snapshot();
        var vmId = snapshot.Length == 0 ? null : await TryGetPairedVmAsync(ct).ConfigureAwait(false);
        if (vmId is null) {
          if (!waitingForVm) {
            VerboseLog.Write(VerboseEvent.BrokerWaitingForVm);
          }

          waitingForVm = true;
          await Task.Delay(snapshot.Length == 0 ? _pollInterval : _distributionInterval, ct).ConfigureAwait(false);
          continue;
        }

        waitingForVm = false;
        using var listener = new Socket((AddressFamily)34, SocketType.Stream, (ProtocolType)1);
        listener.Bind(new HyperVEndpoint(vmId.Value));
        listener.Listen(MAX_SESSIONS);
        VerboseLog.Write(VerboseEvent.BrokerListening);
        await Console.Error.WriteLineAsync("Broker listening for a paired WSL client.").ConfigureAwait(false);
        await AcceptWhileVmUnchangedAsync(listener, vmId.Value, snapshot, serverCertificate, permits, ct)
          .ConfigureAwait(false);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    catch (SocketException error) { throw new CodedException(ErrorCode.BrokerListenFailed, null, error); }
    finally {
      using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(30));

      try { await Task.WhenAll(_active.Values).WaitAsync(grace.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) {
        /* Each session retains ownership until it ends. */
      }
    }
  }

  private async Task AcceptWhileVmUnchangedAsync(Socket listener, Guid vmId, string snapshot,
    X509Certificate2 serverCertificate, SemaphoreSlim permits, CancellationToken ct) {
    while (!ct.IsCancellationRequested) {
      await permits.WaitAsync(ct).ConfigureAwait(false);
      try {
        using var acceptDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        acceptDeadline.CancelAfter(_pollInterval);
        Socket socket;

        try { socket = await listener.AcceptAsync(acceptDeadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
          permits.Release();
          var current = WslVmPresence.Snapshot();
          if (string.Equals(current, snapshot, StringComparison.Ordinal)) {
            continue;
          }

          // The set of VM processes changed: confirm the bound identifier before trusting it again.
          if (current.Length == 0 ||
              await TryGetPairedVmAsync(ct).ConfigureAwait(false) != vmId) {
            return;
          }

          snapshot = current;
          continue;
        }

        var id = Interlocked.Increment(ref _nextSession);
        var session = HandleAsync(socket, serverCertificate, ct);
        _active[id] = session;
        _ = session.ContinueWith(completed =>
        {
          _active.TryRemove(id, out var _);
          permits.Release();
          if (completed.IsFaulted) {
            ReportSessionError(ErrorCode.BrokerSessionFailed);
          }
        }, TaskScheduler.Default);
      }
      catch {
        permits.Release();
        throw;
      }
    }
  }

  private async Task<Guid?> TryGetPairedVmAsync(CancellationToken ct) {
    foreach (var distribution in identity.PairedDistributions()) {
      var vmId = await VmIdProvider.TryGetAsync(distribution, ct).ConfigureAwait(false);
      if (vmId is not null) {
        return vmId;
      }
    }

    return null;
  }

  private async Task HandleAsync(Socket socket, X509Certificate2 serverCertificate, CancellationToken ct) {
    using (socket) {
      var network = new NetworkStream(socket, false);
      await using var networkScope = network.ConfigureAwait(false);
      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(10));
      var handshaking = true;

      try {
        var authenticated = await BrokerTls.AuthenticateAsync(network, serverCertificate, identity,
          deadline.Token, _options).ConfigureAwait(false);
        await using var authenticatedScope = authenticated.ConfigureAwait(false);
        handshaking = false;
        VerboseLog.Write(VerboseEvent.BrokerPeerAuthenticated);
        await RunChannelAsync(authenticated, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
      catch (Exception error) {
        ReportSessionError(error switch {
          CodedException known => known.Code,
          var _ when handshaking => ErrorCode.TlsHandshakeFailed,
          var _ => ErrorCode.BrokerSessionFailed
        });
      }
    }
  }

  private async Task RunChannelAsync(AuthenticatedBrokerStream authenticated, CancellationToken ct) {
    switch (authenticated.Channel) {
      case BrokerChannel.GpgAgentExtra:
      {
        VerboseLog.Write(VerboseEvent.BrokerAgentSessionStarted);
        var agent = await GpgExtraSocketConnector.ConnectAsync(_options.GpgExtraSocketPath, ct).ConfigureAwait(false);
        await using var agentScope = agent.ConfigureAwait(false);
        await RawStreamBridge.RunAsync(authenticated.Stream, agent, ct).ConfigureAwait(false);
        VerboseLog.Write(VerboseEvent.BrokerAgentSessionFinished);
        break;
      }
      case BrokerChannel.SshAgent:
      {
        VerboseLog.Write(VerboseEvent.BrokerSshSessionStarted);
        await SshAgentBridge.RunAsync(authenticated.Stream, _sshAgent.ExchangeAsync, ct).ConfigureAwait(false);
        VerboseLog.Write(VerboseEvent.BrokerSshSessionFinished);
        break;
      }
      default:
        await PinentryProtocol.RunAsync(authenticated.Stream, authenticated.Origin, true,
          new OriginLabelUi(ui, authenticated.Origin), cache, ct, productVersion).ConfigureAwait(false);
        break;
    }
  }

  // The peer only ever sees the connection close; the reason stays on this side.
  private void ReportSessionError(ErrorCode code) {
    ErrorReporter.Report(code);
    errorLog?.Write(code);
  }
}
