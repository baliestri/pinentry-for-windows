// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class ModuleTemplateTests {
  [Fact]
  public async Task Template_becomes_a_release_that_declares_every_target() {
    var template = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "module.template.json"),
      TestContext.Current.CancellationToken);
    var json = template.Replace("__VERSION__", "1.0.0", StringComparison.Ordinal)
      .Replace("\"__CONTRACT__\"", ContractVersion.CURRENT.ToString(CultureInfo.InvariantCulture),
        StringComparison.Ordinal);

    var release = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ModuleRelease);

    Assert.NotNull(release);
    Assert.Equal("tunnel", release.Name);
    Assert.Equal(Enum.GetValues<TunnelTarget>().Select(static target => target.Protocol()), release.Protocols,
      StringComparer.Ordinal);
    Assert.Equal([
      ModuleCapabilities.CLI, ModuleCapabilities.TUNNEL_HOST, ModuleCapabilities.TUNNEL_CLIENT,
      ModuleCapabilities.DOCTOR
    ], release.Capabilities, StringComparer.Ordinal);
  }
}
