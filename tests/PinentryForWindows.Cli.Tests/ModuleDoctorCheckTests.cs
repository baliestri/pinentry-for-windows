// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Cli.Doctor;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleDoctorCheckTests : IDisposable {
  private readonly FakeModuleRoot _root = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose()
    => _root.Dispose();

  [Fact]
  public async Task Report_of_a_module_becomes_a_section_of_its_own() {
    _root.Install(FakeModuleRoot.Manifest());

    var findings = await Check().RunAsync(Ct);

    var listed = Assert.Single(findings, static finding => InSection(finding, ModuleDoctorCheck.SECTION));
    Assert.Equal("fake", listed.Name);
    Assert.Equal("1.0.0 (managed)", listed.Details);
    var section = findings.Where(static finding => InSection(finding, "MODULE FAKE")).ToArray();
    Assert.Equal(["fake target", "fake agent"], section.Select(static finding => finding.Name), StringComparer.Ordinal);
    Assert.Equal(DoctorSeverity.Ok, section[0].Severity);
    Assert.Equal(DoctorSeverity.Warn, section[1].Severity);
    Assert.Equal(ErrorCode.AgentSocketUnavailable, section[1].Code);
  }

  [Fact]
  public void Section_of_a_module_is_named_after_it()
    => Assert.Equal("MODULE FAKE", ModuleDoctorCheck.SectionFor("fake"));

  [Fact]
  public async Task Invalid_report_is_a_warning_with_pfw701() {
    _root.Install(FakeModuleRoot.Manifest(), mode: "doctor-invalid");

    var finding = Assert.Single(await Check().RunAsync(Ct), static finding => InSection(finding, "MODULE FAKE"));

    Assert.Equal(DoctorSeverity.Warn, finding.Severity);
    Assert.Equal(ErrorCode.ModuleManifestInvalid, finding.Code);
  }

  [Fact]
  public async Task Silent_module_is_stopped_and_reported_with_pfw707() {
    _root.Install(FakeModuleRoot.Manifest(), mode: "doctor-hang");
    var elapsed = Stopwatch.StartNew();

    var finding = Assert.Single(await Check(TimeSpan.FromSeconds(1)).RunAsync(Ct),
      static finding => InSection(finding, "MODULE FAKE"));

    Assert.Equal(ErrorCode.ModuleTimedOut, finding.Code);
    Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(20), $"took {elapsed.Elapsed}");
  }

  [Fact]
  public async Task Module_without_the_doctor_capability_is_only_listed() {
    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.CLI));

    var finding = Assert.Single(await Check().RunAsync(Ct));

    Assert.Equal(ModuleDoctorCheck.SECTION, finding.Section);
  }

  [Fact]
  public async Task Broken_module_is_listed_with_its_problem() {
    _root.Install(FakeModuleRoot.Manifest("other"), "fake");

    var finding = Assert.Single(await Check().RunAsync(Ct));

    Assert.Equal(DoctorSeverity.Warn, finding.Severity);
    Assert.Equal(ErrorCode.ModuleManifestInvalid, finding.Code);
  }

  [Fact]
  public async Task No_modules_is_information_only()
    => Assert.Equal(DoctorSeverity.Info, Assert.Single(await Check().RunAsync(Ct)).Severity);

  private static bool InSection(DoctorFinding finding, string section)
    => string.Equals(finding.Section, section, StringComparison.Ordinal);

  private ModuleDoctorCheck Check(TimeSpan? timeout = null)
    => new(new ModuleCatalog(new ModuleRoots(_root.Root, null)), static () => "core-for-tests", Process.Start,
      timeout);
}
