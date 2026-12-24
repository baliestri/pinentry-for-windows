// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Commands;

/// <summary>What <c>pfw-tunnel --pfw-doctor</c> answers. pfw shows it; <c>pfw tunnel configure</c> makes repairs.</summary>
internal static class DoctorReport {
  public static async Task WriteAsync(TunnelConfigStore store,
    Func<TunnelConfig, CancellationToken, Task<IReadOnlyList<ModuleDoctorItem>>> check, Stream output,
    CancellationToken ct) {
    IReadOnlyList<ModuleDoctorItem> checks;
    try { checks = await check(store.Load(), ct).ConfigureAwait(false); }
    catch (CodedException error) { checks = [Problem(ModuleCheckState.Fail, "configuration", error)]; }

    await JsonSerializer.SerializeAsync(output, new ModuleDoctorReport(ContractVersion.CURRENT, checks),
      ContractsJsonContext.Default.ModuleDoctorReport, ct).ConfigureAwait(false);
  }

  public static ModuleDoctorItem Problem(ModuleCheckState state, string title, CodedException error)
    => new(state, title, error.Detail ?? ErrorCatalog.Get(error.Code).Title, (int)error.Code);
}
