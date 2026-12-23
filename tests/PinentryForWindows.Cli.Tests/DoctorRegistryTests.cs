// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Doctor;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Tests;

public sealed class DoctorRegistryTests {
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Failure_exits_1_and_is_rendered_with_its_section_and_code() {
    var output = new StringWriter();
    var registry = new DoctorRegistry("DOCTOR / tests", output)
      .Add(Check(new DoctorFinding("SECTION", "thing", DoctorSeverity.Fail, "broken", Code: ErrorCode.ModuleNotFound)));

    Assert.Equal(1, await registry.RunAsync(false, false, Ct));

    var text = output.ToString();
    Assert.Contains("SECTION", text, StringComparison.Ordinal);
    Assert.Contains("PFW703", text, StringComparison.Ordinal);
    Assert.Contains("1 check(s) failed", text, StringComparison.Ordinal);
  }

  [Fact]
  public async Task Warnings_alone_exit_0()
    => Assert.Equal(0, await new DoctorRegistry("DOCTOR / tests", new StringWriter())
      .Add(Check(new DoctorFinding("SECTION", "thing", DoctorSeverity.Warn, "odd")))
      .RunAsync(false, false, Ct));

  [Fact]
  public async Task A_check_that_throws_becomes_a_failure_and_the_others_still_run() {
    var registry = new DoctorRegistry("DOCTOR / tests", new StringWriter())
      .Add(new DelegateDoctorCheck("Checking broken...", static _ => throw new IOException("disk")))
      .Add(Check(new DoctorFinding("SECTION", "after", DoctorSeverity.Ok, "fine")));

    var findings = await registry.CollectAsync(null, Ct);

    Assert.Equal(DoctorSeverity.Fail, findings[0].Severity);
    Assert.Equal(ErrorCode.FileAccessFailed, findings[0].Code);
    Assert.Equal("after", findings[1].Name);
  }

  [Fact]
  public async Task Fix_flag_applies_fixes_without_prompting_and_checks_again() {
    var fixedOnce = false;
    var output = new StringWriter();
    var registry = new DoctorRegistry("DOCTOR / tests", output).Add(new DelegateDoctorCheck("Checking...",
      _ => Task.FromResult<IReadOnlyList<DoctorFinding>>([
        fixedOnce
          ? new DoctorFinding("SECTION", "thing", DoctorSeverity.Ok, "repaired")
          : new DoctorFinding("SECTION", "thing", DoctorSeverity.Warn, "broken", "Repair it", _ =>
          {
            fixedOnce = true;
            return Task.CompletedTask;
          })
      ])));

    Assert.Equal(0, await registry.RunAsync(true, false, Ct));

    Assert.True(fixedOnce);
    Assert.Contains("AFTER FIXES", output.ToString(), StringComparison.Ordinal);
    Assert.Contains("repaired", output.ToString(), StringComparison.Ordinal);
  }

  private static DelegateDoctorCheck Check(DoctorFinding finding)
    => new("Checking...", _ => Task.FromResult<IReadOnlyList<DoctorFinding>>([finding]));
}
