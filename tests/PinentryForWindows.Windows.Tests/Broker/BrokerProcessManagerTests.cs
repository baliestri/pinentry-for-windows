// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class BrokerProcessManagerTests {
  [Fact]
  public void Pid_record_round_trips_and_rejects_malformed_text() {
    var record = new BrokerProcessManager.BrokerPidRecord(4321, 639000000000000000L, true, true);
    var serialized = BrokerProcessManager.SerializePidRecord(record);

    Assert.True(BrokerProcessManager.TryParsePidRecord(serialized, out var parsed));
    Assert.Equal(record, parsed);

    // Written by releases without SSH forwarding.
    Assert.True(BrokerProcessManager.TryParsePidRecord("4321\n639000000000000000\n1\n", out var older));
    Assert.Equal(record with { EnableSshAgent = false }, older);

    Assert.False(BrokerProcessManager.TryParsePidRecord(string.Empty, out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("not-a-pid\n123\n1\n", out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("1234\n0\n1\n", out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("1234\n999\n", out var _));
  }

  [Fact]
  public void Status_returns_stopped_and_cleans_stale_pid_file() {
    var directory = TestDirectory();
    try {
      var pidPath = Path.Combine(directory, "broker.pid");
      File.WriteAllText(pidPath, "999999\n123456\n1\n", Encoding.UTF8);

      var exitCode = BrokerProcessManager.Status(directory);

      Assert.Equal(1, exitCode);
      Assert.False(File.Exists(pidPath));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void FormatAutostartCommand_includes_optional_agent_flags_when_enabled() {
    var plain = BrokerProcessManager.FormatAutostartCommand(@"C:\Tools\pfw.exe", @"C:\Data\broker",
      new BrokerOptions());
    Assert.Equal("\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\"", plain);

    var withAgent = BrokerProcessManager.FormatAutostartCommand(@"C:\Tools\pfw.exe", @"C:\Data\broker",
      new BrokerOptions(true, @"C:\GnuPG\S.gpg-agent.extra"));
    Assert.Equal(
      "\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\" --enable-gpg-agent --gpg-extra-socket \"C:\\GnuPG\\S.gpg-agent.extra\"",
      withAgent);

    var withSsh = BrokerProcessManager.FormatAutostartCommand(@"C:\Tools\pfw.exe", @"C:\Data\broker",
      new BrokerOptions(true, EnableSshAgent: true, SshAgentPipe: "my-agent"));
    Assert.Equal(
      "\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\" --enable-gpg-agent --enable-ssh-agent --ssh-agent-pipe \"my-agent\"",
      withSsh);
  }

  [Fact]
  public void Broker_options_survive_the_command_line() {
    var options = new BrokerOptions(true, @"C:\GnuPG\S.gpg-agent.extra", true, "my-agent");
    Assert.True(BrokerCommand.TryParseBrokerInvocation([@"C:\Data\broker", .. options.ToArguments()],
      out var directory, out var parsed));
    Assert.Equal(@"C:\Data\broker", directory);
    Assert.Equal(options, parsed);
  }

  [Theory]
  [InlineData("--ssh-agent-pipe", "my-agent")]
  [InlineData("--enable-ssh-agent", "--ssh-agent-pipe")]
  [InlineData("--enable-ssh-agent", "--ssh-agent-pipe", @"\\server\pipe\agent")]
  [InlineData("--gpg-extra-socket", @"C:\GnuPG\S.gpg-agent.extra")]
  public void Incomplete_broker_options_are_refused(params string[] arguments)
    => Assert.False(BrokerCommand.TryParseBrokerInvocation(arguments, out var _, out var _));

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }
}
