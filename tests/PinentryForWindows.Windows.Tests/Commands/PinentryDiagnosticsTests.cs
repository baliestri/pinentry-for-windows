// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Commands;

public sealed class PinentryDiagnosticsTests {
  private const string BROKER_DIRECTORY = @"C:\Data\broker";

  // Any existing file works: the check never starts the executable.
  private readonly static string _executable = Environment.ProcessPath!;

  [Fact]
  public void Autostart_from_before_subcommands_is_reported_with_a_fix() {
    var command = $"\"{_executable}\" --broker \"{BROKER_DIRECTORY}\"";
    Assert.Equal(BROKER_DIRECTORY, BrokerProcessManager.LegacyAutostartDirectory(command, _executable));

    var check = PinentryDiagnostics.AutostartCheck(command, _executable);
    Assert.Equal(ErrorCode.AutostartEntryInvalid, check.Code);
    Assert.NotNull(check.FixDescription);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void Current_autostart_is_accepted(bool enableGpgAgent) {
    var command = BrokerProcessManager.FormatAutostartCommand(_executable, BROKER_DIRECTORY,
      new BrokerOptions(enableGpgAgent));
    Assert.Null(PinentryDiagnostics.AutostartCheck(command, _executable).Code);
  }

  [Fact]
  public void Old_form_of_another_executable_is_left_alone() {
    // That executable may be an older release that still accepts the old form.
    var command = $"\"{_executable}\" --broker \"{BROKER_DIRECTORY}\"";
    Assert.Null(PinentryDiagnostics.AutostartCheck(command, @"C:\Other\pfw.exe").Code);
  }

  [Fact]
  public void Missing_executable_is_still_reported() {
    var check = PinentryDiagnostics.AutostartCheck(@"""C:\missing\pfw.exe"" broker start ""C:\Data""", _executable);
    Assert.Equal(ErrorCode.AutostartEntryInvalid, check.Code);
    Assert.Contains("missing executable", check.Details, StringComparison.Ordinal);
  }
}
