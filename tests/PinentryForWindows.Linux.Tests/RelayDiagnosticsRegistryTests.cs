// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Doctor;
using PinentryForWindows.Linux.Commands;

namespace PinentryForWindows.Linux.Tests;

public sealed class RelayDiagnosticsRegistryTests {
  [Fact]
  public void Registry_runs_relay_checks_before_the_module_check() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var registry = RelayDiagnostics.CreateRegistry(new ProductInfo("pfw", "tests", "3.0.0", "abc1234", "2026-12-20"),
      Path.Combine(Path.GetTempPath(), "pfw-relay-absent"));

    Assert.Equal(5, registry.Checks.Count);
    Assert.IsType<ModuleDoctorCheck>(registry.Checks[^1]);
  }
}
