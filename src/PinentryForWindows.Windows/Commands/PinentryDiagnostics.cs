// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Win32;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Doctor;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Modules;

namespace PinentryForWindows.Windows.Commands;

internal static class PinentryDiagnostics {
  internal static DoctorRegistry CreateRegistry(ProductInfo product, TextWriter? output = null)
    => new DoctorRegistry("DOCTOR / local & WSL2 bridge diagnostics", output)
      .Add(new DelegateDoctorCheck("Checking environment and Windows Hello...",
        _ => Task.FromResult(EnvironmentChecks(product.DisplayVersion))))
      .Add(Collect("Checking Windows GnuPG configuration...", AddGnuPgCheckAsync))
      .Add(Collect("Checking WSL2 bridge and broker...", AddBridgeChecksAsync))
      .Add(new ModuleDoctorCheck(WindowsModules.CreateCatalog(), WindowsModules.CorePath, ChildProcessGate.Start));

  private static IReadOnlyList<DoctorFinding> EnvironmentChecks(string productVersion) {
    var helloAvailable = new NativeWebAuthnPrf().IsAvailable;
    return [
      new DoctorFinding("ENVIRONMENT", "executable", DoctorSeverity.Ok,
        $"{productVersion} ({Environment.ProcessPath ?? "unknown"})"),
      new DoctorFinding("ENVIRONMENT", "windows hello (prf)", helloAvailable ? DoctorSeverity.Ok : DoctorSeverity.Warn,
        helloAvailable
          ? "platform authenticator available (PRF verified only when used)"
          : "platform authenticator unavailable; persistent cache disabled",
        Code: helloAvailable ? null : ErrorCode.HelloCacheUnavailable),
      new DoctorFinding("ENVIRONMENT", "cache directory", DoctorSeverity.Ok, PinentryPaths.DataDirectory)
    ];
  }

  private static DelegateDoctorCheck Collect(string status, Func<List<DoctorFinding>, CancellationToken, Task> add)
    => new(status, async ct =>
    {
      var findings = new List<DoctorFinding>();
      await add(findings, ct).ConfigureAwait(false);
      return findings;
    });

  private static async Task AddGnuPgCheckAsync(List<DoctorFinding> checks, CancellationToken ct) {
    var homeDir = await GnuPgConfigManager.TryResolveHomeDirectoryAsync(ct).ConfigureAwait(false);
    if (homeDir is null) {
      checks.Add(new DoctorFinding("GNUPG", "gpgconf", DoctorSeverity.Warn,
        "not found in PATH — install GnuPG to configure pinentry", Code: ErrorCode.GpgConfNotFound));
      return;
    }

    var configured = await GnuPgConfigManager.ReadConfiguredPinentryAsync(homeDir, ct).ConfigureAwait(false);
    var executable = Environment.ProcessPath ?? string.Empty;
    if (configured is not null &&
        string.Equals(configured, executable, StringComparison.OrdinalIgnoreCase)) {
      checks.Add(new DoctorFinding("GNUPG", "gpg-agent.conf", DoctorSeverity.Ok, "points to this pinentry"));
      return;
    }

    var detail = configured is null
      ? "no pinentry-program configured"
      : $"points to {configured}";
    checks.Add(new DoctorFinding("GNUPG", "gpg-agent.conf", DoctorSeverity.Warn, detail,
      "Update Windows gpg-agent.conf to use this pfw executable",
      token => GnuPgConfigManager.ConfigurePinentryAsync(homeDir, executable, true, true, token)));
  }

  private static async Task AddBridgeChecksAsync(List<DoctorFinding> checks, CancellationToken ct) {
    var brokerDir = BrokerProcessManager.DefaultBrokerDirectory;
    var identity = new BrokerIdentity(brokerDir);
    DateTime? brokerExpiry;
    IReadOnlyList<PairedClient> clients;
    try {
      brokerExpiry = identity.ServerCertificateExpiry();
      clients = identity.Clients.List();
    }
    catch (Exception error) when (error is IOException or CryptographicException or UnauthorizedAccessException
                                    or CodedException) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "certificates", DoctorSeverity.Fail, "could not be read",
        Code: ErrorCode.BrokerIdentityDamaged));
      return;
    }

    if (brokerExpiry is null) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "status", DoctorSeverity.Info,
        "not configured (optional; run: pfw configure --bridge)"));
      return;
    }

    AddCertificateCheck(checks, "broker certificate", brokerExpiry.Value, ErrorCode.BrokerCertificateExpired,
      "Renew expired broker certificate",
      _ =>
      {
        identity.RenewServerCertificate();
        return Task.CompletedTask;
      });

    AddClientChecks(checks, identity.Clients, clients);
    if (clients.Count > 0 &&
        await WslDistributions.ListAsync(ct).ConfigureAwait(false) is { } installed) {
      checks.AddRange(MissingDistributionChecks(clients, installed));
    }

    var hyperVRegistered = IsHyperVServiceRegistered();
    checks.Add(new DoctorFinding("WSL2 BRIDGE", "hyper-v service",
      hyperVRegistered ? DoctorSeverity.Ok : DoctorSeverity.Fail,
      hyperVRegistered
        ? "registered in HKLM"
        : "not registered — run elevated: reg add \"HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Virtualization\\GuestCommunicationServices\\" +
          HyperVEndpoint.ServiceId + "\" /v ElementName /t REG_SZ /d \"PinentryForWindows Broker\" /f",
      Code: hyperVRegistered ? null : ErrorCode.HyperVServiceNotRegistered));

    AddBrokerProcessAndAutostartChecks(checks, brokerDir);
    if (new BrokerErrorLog(brokerDir).ReadLast() is { } last) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "last broker error", DoctorSeverity.Info,
        $"{last.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}: " +
        ErrorCatalog.Get(last.Code).Title, Code: last.Code));
    }
  }

  private static void AddClientChecks(List<DoctorFinding> checks, ClientRegistry registry,
    IReadOnlyList<PairedClient> clients) {
    foreach (var client in clients)
      AddCertificateCheck(checks, $"client {client.Origin}", client.Expiry, ErrorCode.RelayCertificateExpired,
        detailSuffix: $"; {DescribeGrants(client.Grants, registry.PendingLegacyApprovals(client))}");
  }

  /// <summary>Names the approvals from 2.x too, so that they do not look lost before the broker converts them.</summary>
  internal static string DescribeGrants(IReadOnlyList<string> grants, IReadOnlyList<string> pending) {
    var description = "grants: " + (grants.Count == 0 ? "none" : string.Join(", ", grants));
    return pending.Count == 0
      ? description
      : $"{description}; approved in 2.x: {string.Join(", ", pending)} (converted when the broker starts)";
  }

  /// <summary>Pairings whose <c>wsl:</c> distribution is no longer registered in WSL.</summary>
  internal static IEnumerable<DoctorFinding> MissingDistributionChecks(IReadOnlyList<PairedClient> clients,
    IReadOnlyList<string> installed) {
    foreach (var client in clients) {
      if (!client.Origin.StartsWith("wsl:", StringComparison.Ordinal)) {
        continue;
      }

      var name = client.Origin["wsl:".Length..];
      if (!installed.Contains(name, StringComparer.OrdinalIgnoreCase)) {
        yield return new DoctorFinding("WSL2 BRIDGE", $"client {client.Origin}", DoctorSeverity.Warn,
          $"distribution {name} is not installed; remove its pairing with: pfw client remove {client.Origin}");
      }
    }
  }

  private static void AddBrokerProcessAndAutostartChecks(List<DoctorFinding> checks, string brokerDir) {
    if (BrokerProcessManager.TryGetRunning(brokerDir, out var running)) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "broker process", DoctorSeverity.Ok,
        $"running ({running})"));
    }
    else if (BrokerProcessManager.HasStalePidFile(brokerDir)) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "broker process", DoctorSeverity.Warn,
        "stale broker.pid found",
        "Remove stale broker.pid",
        _ =>
        {
          BrokerProcessManager.DeletePidFile(brokerDir);
          return Task.CompletedTask;
        }));
    }
    else {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", "broker process", DoctorSeverity.Info,
        "stopped (start with: pfw broker start)"));
    }

    // Listing never throws; a damaged module is reported by its own check.
    var tunnelInstalled = WindowsModules.CreateCatalog().List()
      .Any(static listing => listing is { Name: "tunnel", Module: not null });
    checks.Add(AutostartCheck(BrokerProcessManager.GetAutostartCommand(), Environment.ProcessPath, tunnelInstalled));
  }

  internal static DoctorFinding AutostartCheck(string? autostart, string? currentExecutable,
    bool tunnelInstalled = false) {
    if (autostart is null) {
      return new DoctorFinding("WSL2 BRIDGE", "autostart", DoctorSeverity.Info, "not configured");
    }

    if (currentExecutable is not null &&
        BrokerProcessManager.LegacyAutostartDirectory(autostart, currentExecutable) is { } legacyDirectory) {
      return new DoctorFinding("WSL2 BRIDGE", "autostart", DoctorSeverity.Warn,
        "uses a command from before v2.2.0, so the broker does not start at sign-in; run pfw broker autostart enable",
        "Update HKCU broker autostart entry to the current command",
        _ =>
        {
          BrokerProcessManager.EnableAutostart(legacyDirectory);
          return Task.CompletedTask;
        }, ErrorCode.AutostartEntryInvalid);
    }

    var exePath = ExtractQuotedPrefix(autostart);
    var valid = exePath is not null && File.Exists(exePath);
    // Only this executable's entry is rewritten: another one may be a 2.x release that still forwards agents.
    if (valid &&
        currentExecutable is not null &&
        string.Equals(exePath, currentExecutable, StringComparison.OrdinalIgnoreCase) &&
        BrokerCommand.HasLegacyFlags(autostart)) {
      var directory = BrokerProcessManager.AutostartDirectory(autostart, currentExecutable) ??
                      BrokerProcessManager.DefaultBrokerDirectory;
      var details = "the broker autostart entry still has forwarding options from 2.x; the tunnel module does that " +
                    (tunnelInstalled
                      ? "now. To forward the same agents with it, run: pfw doctor --fix"
                      : "now. To keep forwarding, install it before the repair: pfw module install tunnel");
      if (BrokerCommand.HasLegacyLocations(autostart)) {
        details += ". A custom socket or pipe is not carried over; set it with 'pfw tunnel enable gpg --socket' or " +
                   "'pfw tunnel enable ssh --pipe'";
      }

      return new DoctorFinding("WSL2 BRIDGE", "autostart", DoctorSeverity.Warn, details,
        "Rewrite HKCU broker autostart entry and forward the same agents with the tunnel module, if installed",
        token => MoveForwardingAsync(BrokerCommand.LegacyTargets(autostart), directory, token));
    }

    Func<CancellationToken, Task>? fixAutostart = valid
      ? null
      : static _ =>
      {
        BrokerProcessManager.DisableAutostart();
        return Task.CompletedTask;
      };
    return new DoctorFinding("WSL2 BRIDGE", "autostart", valid ? DoctorSeverity.Ok : DoctorSeverity.Warn,
      valid ? "configured in HKCU Run" : $"points to missing executable ({exePath})",
      valid ? null : "Disable broken HKCU broker autostart entry",
      fixAutostart, valid ? null : ErrorCode.AutostartEntryInvalid);
  }

  /// <summary>
  ///   Enables the targets in the tunnel module, or gives <see langword="false" /> when it is not installed.
  /// </summary>
  internal static async Task<bool> TryEnableTargetsAsync(IReadOnlyList<string> targets,
    Func<string[], CancellationToken, Task<int?>> runTunnel, CancellationToken ct) {
    foreach (var target in targets)
      switch (await runTunnel(["enable", target], ct).ConfigureAwait(false)) {
        case null:
          return false;
        case not 0:
          throw new CodedException(ErrorCode.FileAccessFailed, "the tunnel module could not enable forwarding");
      }

    return true;
  }

  /// <summary>The entry is rewritten last: after a failure it still names what to forward.</summary>
  private static async Task MoveForwardingAsync(IReadOnlyList<string> targets, string brokerDirectory,
    CancellationToken ct) {
    var modules = new ModuleDispatcher(WindowsModules.CreateCatalog(), WindowsModules.CorePath, ChildProcessGate.Start);
    var enabled = await TryEnableTargetsAsync(targets, (args, token) => modules.TryRunAsync("tunnel", args, token), ct)
      .ConfigureAwait(false);
    BrokerProcessManager.EnableAutostart(brokerDirectory);
    if (!enabled) {
      Console.WriteLine("The tunnel module is not installed, so nothing is forwarded. To forward the same agents: " +
                        $"pfw module install tunnel, then {string.Join(" and ", targets.Select(static target => $"pfw tunnel enable {target}"))}");
    }
  }

  private static void AddCertificateCheck(List<DoctorFinding> checks, string name, DateTime expiry,
    ErrorCode expiredCode, string? expiredFixDescription = null, Func<CancellationToken, Task>? expiredFix = null,
    string detailSuffix = "") {
    var now = DateTime.UtcNow;
    var date = expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    if (CertificateLifetime.IsExpired(expiry, now)) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", name, DoctorSeverity.Fail, $"expired on {date}{detailSuffix}",
        expiredFixDescription, expiredFix, expiredCode));
    }
    else if (CertificateLifetime.IsExpiringSoon(expiry, now)) {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", name, DoctorSeverity.Warn, $"expires on {date}{detailSuffix}"));
    }
    else {
      checks.Add(new DoctorFinding("WSL2 BRIDGE", name, DoctorSeverity.Ok, $"valid until {date}{detailSuffix}"));
    }
  }

  private static bool IsHyperVServiceRegistered() {
    using var key = Registry.LocalMachine.OpenSubKey(
      @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
      HyperVEndpoint.ServiceId);
    return key is not null;
  }

  private static string? ExtractQuotedPrefix(string command) {
    if (!command.StartsWith('"')) {
      return null;
    }

    var end = command.IndexOf('"', 1);
    return end > 1 ? command[1..end] : null;
  }
}
