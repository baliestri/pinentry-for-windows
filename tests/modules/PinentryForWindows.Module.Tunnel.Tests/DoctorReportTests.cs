// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class DoctorReportTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  private TunnelConfigStore Store => new(Path.Combine(_directory, "tunnel.json"));

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public async Task Report_carries_the_checks_of_the_saved_configuration() {
    Store.Save(new TunnelConfig(Ssh: true));
    var report = await ReportAsync(static config =>
      [new ModuleDoctorItem(ModuleCheckState.Ok, "ssh", config.Ssh ? "enabled" : "disabled")]);
    Assert.Equal(ContractVersion.CURRENT, report.ContractVersion);
    Assert.Equal(new ModuleDoctorItem(ModuleCheckState.Ok, "ssh", "enabled"), Assert.Single(report.Checks));
  }

  [Fact]
  public async Task Unreadable_configuration_is_a_finding_and_not_a_crash() {
    await File.WriteAllTextAsync(Store.Path, "{", TestContext.Current.CancellationToken);
    var report = await ReportAsync(static _ => throw new InvalidOperationException("there is nothing to check"));
    var check = Assert.Single(report.Checks);
    Assert.Equal((ModuleCheckState.Fail, "configuration"), (check.State, check.Title));
    Assert.Contains(Store.Path, check.Detail, StringComparison.Ordinal);
  }

  private async Task<ModuleDoctorReport> ReportAsync(Func<TunnelConfig, IReadOnlyList<ModuleDoctorItem>> check) {
    var ct = TestContext.Current.CancellationToken;
    using var output = new MemoryStream();
    await DoctorReport.WriteAsync(Store, (config, _) => Task.FromResult(check(config)), output, ct)
      .ConfigureAwait(false);
    return JsonSerializer.Deserialize(output.ToArray(), ContractsJsonContext.Default.ModuleDoctorReport)!;
  }
}
