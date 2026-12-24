// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Contracts.Tests;

public sealed class ModuleContractsTests {
  private readonly static ModuleManifest _manifest = new("tunnel", "1.2.3", ContractVersion.CURRENT,
    "Forwards gpg-agent and SSH", "pfw-tunnel.exe", [KnownProtocols.SSH_AGENT],
    [ModuleCapabilities.CLI, ModuleCapabilities.DOCTOR]);

  [Fact]
  public void Manifest_round_trips_with_camel_case_fields() {
    var json = JsonSerializer.Serialize(_manifest, ContractsJsonContext.Default.ModuleManifest);

    Assert.Contains($"\"contractVersion\": {ContractVersion.CURRENT}", json, StringComparison.Ordinal);
    Assert.Contains("\"executable\": \"pfw-tunnel.exe\"", json, StringComparison.Ordinal);
    var read = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ModuleManifest);
    Assert.NotNull(read);
    Assert.Equal(_manifest.Name, read.Name);
    Assert.Equal(_manifest.Version, read.Version);
    Assert.Equal(_manifest.ContractVersion, read.ContractVersion);
    Assert.Equal(_manifest.Description, read.Description);
    Assert.Equal(_manifest.Executable, read.Executable);
    Assert.Equal(_manifest.Protocols, read.Protocols);
    Assert.Equal(_manifest.Capabilities, read.Capabilities);
  }

  [Theory]
  [InlineData(
    """{"name":"t","version":"1.0.0","contractVersion":1,"description":"d","protocols":[],"capabilities":[]}""")]
  [InlineData(
    """{"name":"t","version":"1.0.0","contractVersion":1,"description":"d","executable":null,"protocols":[],"capabilities":[]}""")]
  public void Manifest_without_an_executable_is_rejected(string json)
    => Assert.Throws<JsonException>(()
      => JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ModuleManifest));

  [Fact]
  public void Unknown_fields_are_ignored_so_additions_keep_the_contract() {
    const string JSON =
      """{"name":"t","version":"1.0.0","contractVersion":1,"description":"d","executable":"pfw-t","protocols":[],"capabilities":["cli","future"],"homepage":"x"}""";

    var read = JsonSerializer.Deserialize(JSON, ContractsJsonContext.Default.ModuleManifest);

    Assert.NotNull(read);
    Assert.Equal(["cli", "future"], read.Capabilities);
    Assert.True(read.Has(ModuleCapabilities.CLI));
    Assert.False(read.Declares(KnownProtocols.SSH_AGENT));
  }

  [Fact]
  public void Release_keeps_runtime_keys_and_becomes_an_installed_manifest() {
    const string JSON = """
      {"name":"tunnel","version":"1.0.0","contractVersion":1,"description":"d","protocols":["pfw-ssh-agent/1"],
       "capabilities":["cli"],"assets":{"win-x64":{"file":"pfw-tunnel-windows-x86_64.exe","sha256":"AB"}}}
      """;

    var release = JsonSerializer.Deserialize(JSON, ContractsJsonContext.Default.ModuleRelease);

    Assert.NotNull(release);
    Assert.Equal("pfw-tunnel-windows-x86_64.exe", release.Assets["win-x64"].File);
    var manifest = release.ToManifest("pfw-tunnel.exe");
    Assert.Equal("pfw-tunnel.exe", manifest.Executable);
    Assert.Equal(release.Protocols, manifest.Protocols);
    Assert.Equal(release.ContractVersion, manifest.ContractVersion);
  }

  [Fact]
  public void Doctor_report_writes_states_in_lowercase() {
    var report = new ModuleDoctorReport(ContractVersion.CURRENT,
      [new ModuleDoctorItem(ModuleCheckState.Warn, "agent", "down", 503)]);

    var json = JsonSerializer.Serialize(report, ContractsJsonContext.Default.ModuleDoctorReport);

    Assert.Contains("\"state\": \"warn\"", json, StringComparison.Ordinal);
    var read = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ModuleDoctorReport);
    Assert.NotNull(read);
    var item = Assert.Single(read.Checks);
    Assert.Equal(ModuleCheckState.Warn, item.State);
    Assert.Equal(503, item.Code);
  }

  [Theory]
  [InlineData(ModuleCheckState.Ok, "ok")]
  [InlineData(ModuleCheckState.Info, "info")]
  [InlineData(ModuleCheckState.Warn, "warn")]
  [InlineData(ModuleCheckState.Fail, "fail")]
  public void Every_doctor_state_round_trips_by_its_wire_name(ModuleCheckState state, string name) {
    var report = new ModuleDoctorReport(ContractVersion.CURRENT, [new ModuleDoctorItem(state, "t")]);

    var json = JsonSerializer.Serialize(report, ContractsJsonContext.Default.ModuleDoctorReport);

    Assert.Contains($"\"state\": \"{name}\"", json, StringComparison.Ordinal);
    var read = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ModuleDoctorReport);
    Assert.NotNull(read);
    Assert.Equal(state, Assert.Single(read.Checks).State);
  }

  [Fact]
  public void Capabilities_and_variables_keep_their_wire_names() {
    Assert.Equal(["cli", "tunnel-host", "tunnel-client", "doctor"],
    [
      ModuleCapabilities.CLI, ModuleCapabilities.TUNNEL_HOST, ModuleCapabilities.TUNNEL_CLIENT,
      ModuleCapabilities.DOCTOR
    ]);
    Assert.Equal(["PFW_CORE_PATH", "PFW_CONTRACT_VERSION", "PFW_COLOR", "PFW_VERBOSE", "PFW_MODULES_DIR"],
    [
      ModuleEnvironment.CORE_PATH, ModuleEnvironment.CONTRACT_VERSION, ModuleEnvironment.COLOR,
      ModuleEnvironment.VERBOSE, ModuleEnvironment.MODULES_DIR
    ]);
    Assert.Equal(["auto", "never"], [ModuleEnvironment.COLOR_AUTO, ModuleEnvironment.COLOR_NEVER]);
  }

  [Fact]
  public void Contract_range_is_inclusive() {
    Assert.True(ContractVersion.IsSupported(ContractVersion.MINIMUM));
    Assert.True(ContractVersion.IsSupported(ContractVersion.CURRENT));
  }

  [Theory]
  [InlineData(ContractVersion.MINIMUM - 1)]
  [InlineData(ContractVersion.CURRENT + 1)]
  public void Contract_versions_outside_the_range_are_not_supported(int version)
    => Assert.False(ContractVersion.IsSupported(version));

  [Theory]
  [InlineData("tunnel")]
  [InlineData("a")]
  [InlineData("fake-echo")]
  [InlineData("x9")]
  public void Well_formed_module_names_are_accepted(string name)
    => Assert.True(ModuleName.IsValid(name));

  [Theory]
  [InlineData("")]
  [InlineData("Tunnel")]
  [InlineData("-x")]
  [InlineData("x-")]
  [InlineData("x--y")]
  [InlineData("9x")]
  [InlineData("x_y")]
  [InlineData("x.y")]
  [InlineData("../x")]
  [InlineData("abcdefghijklmnopqrstuvwxyzabcdefg")]
  public void Malformed_module_names_are_rejected(string name)
    => Assert.False(ModuleName.IsValid(name));

  [Fact]
  public void Module_names_are_limited_to_the_maximum_length() {
    Assert.True(ModuleName.IsValid(new string('a', ModuleName.MAX_LENGTH)));
    Assert.False(ModuleName.IsValid(new string('a', ModuleName.MAX_LENGTH + 1)));
  }

  [Theory]
  [InlineData("pfw-tunnel.exe", true)]
  [InlineData("pfw-tunnel", true)]
  [InlineData("", false)]
  [InlineData(".", false)]
  [InlineData("..", false)]
  [InlineData("../pfw-tunnel", false)]
  [InlineData("bin/pfw-tunnel", false)]
  [InlineData("bin\\pfw-tunnel", false)]
  [InlineData("C:pfw-tunnel", false)]
  [InlineData(".hidden", false)]
  public void Executable_must_be_a_plain_file_name(string executable, bool valid)
    => Assert.Equal(valid, ModuleName.IsExecutableName(executable));

  [Theory]
  [InlineData(true, "pfw-tunnel.exe")]
  [InlineData(false, "pfw-tunnel")]
  public void Installed_executable_is_named_after_the_module(bool windows, string expected)
    => Assert.Equal(expected, ModuleName.ExecutableFor("tunnel", windows));
}
