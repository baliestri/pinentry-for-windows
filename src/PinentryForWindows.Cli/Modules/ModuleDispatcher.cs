// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Runs <c>pfw &lt;module&gt; ...</c>: the arguments go through unchanged, stdio is inherited, and the module's exit
///   code becomes pfw's. <paramref name="start" /> is where the platform serializes process creation.
/// </summary>
public sealed class ModuleDispatcher(
  ModuleCatalog catalog,
  Func<string> corePath,
  Func<ProcessStartInfo, Process?> start) : ICommandFallback {
  public IReadOnlyList<(string Name, string Summary)> ListCommands()
    => catalog.List().Select(static listing => listing.Module).OfType<InstalledModule>()
      .Where(static module => module.Manifest.Has(ModuleCapabilities.CLI))
      .Select(static module => (module.Name, module.Manifest.Description)).ToArray();

  public async Task<int?> TryRunAsync(string name, string[] args, CancellationToken ct) {
    var module = catalog.Find(name);
    if (module is null ||
        !module.Manifest.Has(ModuleCapabilities.CLI)) {
      return null;
    }

    // Cancellation only stops a module that has not started yet; once running, it owns Ctrl+C.
    ct.ThrowIfCancellationRequested();
    Process? process;
    try { process = start(ModuleProcess.CreateStartInfo(module, corePath(), args)); }
    catch (Win32Exception error) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "the module executable could not be started", error);
    }

    using var owned = process ??
                      throw new CodedException(ErrorCode.ModuleManifestInvalid,
                        "the module executable could not be started");
    // Ctrl+C reaches the module through the shared console; pfw waits for it instead of leaving it behind.
    await owned.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
    return owned.ExitCode;
  }
}
