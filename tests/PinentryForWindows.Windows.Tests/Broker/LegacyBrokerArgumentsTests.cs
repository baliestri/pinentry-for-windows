// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class LegacyBrokerArgumentsTests {
  [Fact]
  public void Autostart_entries_from_2x_still_parse_and_report_the_ignored_flags() {
    Assert.True(BrokerCommand.TryParseInvocation([
      @"C:\data\broker", "--enable-gpg-agent", "--gpg-extra-socket", @"C:\gnupg\S.gpg-agent.extra",
      "--enable-ssh-agent", "--ssh-agent-pipe", "openssh-ssh-agent"
    ], out var directory, out var ignored));
    Assert.Equal(@"C:\data\broker", directory);
    Assert.True(ignored);
  }

  [Fact]
  public void Current_invocations_ignore_nothing() {
    Assert.True(BrokerCommand.TryParseInvocation([], out var directory, out var ignored));
    Assert.False(ignored);
    Assert.False(string.IsNullOrWhiteSpace(directory));
  }

  [Theory]
  [InlineData("--unknown")]
  [InlineData("--gpg-extra-socket")]
  public void Unknown_or_incomplete_options_fail(string option)
    => Assert.False(BrokerCommand.TryParseInvocation([option], out var _, out var _));

  [Fact]
  public void Doctor_recognizes_legacy_autostart_flags() {
    Assert.True(BrokerCommand.HasLegacyFlags(@"""C:\pfw.exe"" broker run ""C:\b"" --enable-ssh-agent"));
    Assert.False(BrokerCommand.HasLegacyFlags(@"""C:\pfw.exe"" broker run ""C:\b"""));
  }

  [Fact]
  public void Legacy_autostart_names_the_targets_to_enable() {
    Assert.Equal(["gpg", "ssh"],
      BrokerCommand.LegacyTargets(@"""C:\pfw.exe"" broker start ""C:\b"" --enable-gpg-agent --enable-ssh-agent"));
    Assert.Equal(["ssh"], BrokerCommand.LegacyTargets(@"""C:\pfw.exe"" broker start ""C:\b"" --enable-ssh-agent"));
    Assert.Empty(BrokerCommand.LegacyTargets(@"""C:\pfw.exe"" broker start ""C:\b"""));
  }

  [Fact]
  public void Custom_locations_are_recognized() {
    Assert.True(BrokerCommand.HasLegacyLocations(@"""C:\pfw.exe"" broker start ""C:\b"" --ssh-agent-pipe ""other"""));
    Assert.False(BrokerCommand.HasLegacyLocations(@"""C:\pfw.exe"" broker start ""C:\b"" --enable-ssh-agent"));
  }
}
