// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Doctor;

/// <summary>
///   Lists the installed modules and runs <c>--pfw-doctor</c> for those with the doctor capability, each within a
///   time limit. A broken, silent or invalid module becomes a warning with its code and never stops the doctor.
/// </summary>
public sealed class ModuleDoctorCheck(
  ModuleCatalog catalog,
  Func<string> corePath,
  Func<ProcessStartInfo, Process?> start,
  TimeSpan? timeout = null
) : IDoctorCheck {
  public const string SECTION = "MODULES";
  private readonly static TimeSpan _defaultTimeout = TimeSpan.FromSeconds(10);
  private readonly TimeSpan _timeout = timeout ?? _defaultTimeout;

  public string Status => "Checking modules...";

  public async Task<IReadOnlyList<DoctorFinding>> RunAsync(CancellationToken ct) {
    var findings = new List<DoctorFinding>();
    var listings = catalog.List();
    foreach (var listing in listings) {
      if (listing.Module is not { } module) {
        findings.Add(new DoctorFinding(SECTION, listing.Name, DoctorSeverity.Warn, "cannot be used",
          Code: listing.Problem));
        continue;
      }

      findings.Add(new DoctorFinding(SECTION, module.Name, DoctorSeverity.Ok,
        $"{module.Manifest.Version} ({(module.External ? "external" : "managed")})"));
      if (module.Manifest.Has(ModuleCapabilities.DOCTOR)) {
        findings.AddRange(await RunModuleDoctorAsync(module, ct).ConfigureAwait(false));
      }
    }

    if (listings.Count == 0) {
      findings.Add(new DoctorFinding(SECTION, "installed", DoctorSeverity.Info,
        "none (optional; see: pfw module --help)"));
    }

    return findings;
  }

  public static string SectionFor(string module)
    => "MODULE " + module.ToUpperInvariant();

  private async Task<IReadOnlyList<DoctorFinding>> RunModuleDoctorAsync(InstalledModule module,
    CancellationToken ct) {
    var section = SectionFor(module.Name);
    var info = ModuleProcess.CreateStartInfo(module, corePath(), ["--pfw-doctor"]);
    info.RedirectStandardInput = true;
    info.RedirectStandardOutput = true;
    info.RedirectStandardError = true;
    info.CreateNoWindow = true;

    Process? process;
    try { process = start(info); }
    catch (Win32Exception) { process = null; }

    if (process is null) {
      return [Warning(section, "could not be started", ErrorCode.ModuleManifestInvalid)];
    }

    using (process) {
      process.StandardInput.Close();
      var diagnostics = process.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
      var read = JsonSerializer.DeserializeAsync(process.StandardOutput.BaseStream,
        ContractsJsonContext.Default.ModuleDoctorReport, CancellationToken.None).AsTask();
      // A pipe read cannot always be cancelled; killing a silent module ends it.
      var finished = await Task.WhenAny(read, Task.Delay(_timeout, ct)).ConfigureAwait(false);
      ModuleDoctorReport? report = null;
      var problem = ErrorCode.ModuleTimedOut;
      if (finished == read) {
        try {
          report = await read.ConfigureAwait(false);
          problem = ErrorCode.ModuleManifestInvalid;
        }
        catch (JsonException) { problem = ErrorCode.ModuleManifestInvalid; }
      }

      Kill(process);
      await ObserveAsync(read, diagnostics).ConfigureAwait(false);
      ct.ThrowIfCancellationRequested();

      if (report is null) {
        return [
          Warning(section,
            problem == ErrorCode.ModuleTimedOut ? "did not answer in time" : "returned an invalid report",
            problem)
        ];
      }

      if (!ContractVersion.IsSupported(report.ContractVersion)) {
        return [Warning(section, "answered with an unsupported contract", ErrorCode.ModuleContractIncompatible)];
      }

      return report.Checks.Select(item => new DoctorFinding(section, item.Title, Map(item.State),
        item.Detail ?? string.Empty, Code: Known(item.Code))).ToArray();
    }
  }

  private static DoctorFinding Warning(string section, string details, ErrorCode code)
    => new(section, "doctor", DoctorSeverity.Warn, details, Code: code);

  private static DoctorSeverity Map(ModuleCheckState state)
    => state switch {
      ModuleCheckState.Ok => DoctorSeverity.Ok,
      ModuleCheckState.Info => DoctorSeverity.Info,
      ModuleCheckState.Warn => DoctorSeverity.Warn,
      var _ => DoctorSeverity.Fail
    };

  private static ErrorCode? Known(int? code)
    => code is { } number && Enum.IsDefined((ErrorCode)number) ? (ErrorCode)number : null;

  private static void Kill(Process process) {
    try {
      if (!process.HasExited) {
        process.Kill(true);
      }
    }
    catch (Exception error) when (error is InvalidOperationException or Win32Exception) {
      /* It exited meanwhile. */
    }
  }

  private static async Task ObserveAsync(params Task[] tasks) {
    try { await Task.WhenAll(tasks).ConfigureAwait(false); }
    catch (Exception error) when (error is JsonException or IOException or OperationCanceledException
                                    or ObjectDisposedException) {
      /* Already turned into a finding. */
    }
  }
}
